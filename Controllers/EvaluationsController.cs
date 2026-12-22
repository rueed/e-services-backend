using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PerformanceApi.Authorization;
using PerformanceApi.Data;
using PerformanceApi.Dtos;
using PerformanceApi.Models;
using PerformanceApi.Services;

namespace PerformanceApi.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize(Policy = ServiceEnabledRequirement.PerformancePolicy)]
public class EvaluationsController : ControllerBase
{
    private readonly AppDbContext _context;
    private readonly PerformanceEmailNotifier _emails;

    public EvaluationsController(AppDbContext context, PerformanceEmailNotifier emails)
    {
        _context = context;
        _emails = emails;
    }

    // The rating actions arrive as one request per objective (the frontend sends the whole
    // batch in parallel); the notifier merges them into one email per batch.

    // The signed-in user's EmployeeCode (the token carries their numeric id).
    private Task<string?> GetMyEmployeeCodeAsync()
    {
        var id = int.TryParse(User.FindFirst("userId")?.Value, out var value) ? value : 0;
        return _context.Users
            .Where(u => u.Id == id)
            .Select(u => u.EmployeeCode)
            .FirstOrDefaultAsync();
    }

    private Task<ObjectiveDto> ToDtoAsync(int objectiveId) =>
        _context.Objectives
            .Where(o => o.Id == objectiveId)
            .Select(ObjectiveDto.Projection)
            .FirstAsync();

    [HttpGet("team-members")]
    [Authorize(Policy = "Manager")]
    public async Task<IActionResult> GetTeamMembers()
    {
        var managerCode = await GetMyEmployeeCodeAsync();

        var members = await _context.Users
            .Where(u => u.ManagerCode == managerCode && u.IsActive)
            .Select(u => new { u.Id, u.FullName, u.Email })
            .ToListAsync();

        return Ok(members);
    }

    // GET /api/evaluations/team-rating-gap (Manager)
    // How far the manager's ratings are from their team's self-ratings: the average of
    // |SelfRating - ManagerRating| over every objective of the manager's active team that
    // has both ratings (an accepted rating counts as a gap of 0).
    [HttpGet("team-rating-gap")]
    [Authorize(Policy = "Manager")]
    public async Task<IActionResult> GetTeamRatingGap()
    {
        var managerCode = await GetMyEmployeeCodeAsync();
        if (managerCode == null) return Unauthorized();

        var gaps = await _context.Objectives
            .Where(o => o.User!.ManagerCode == managerCode && o.User.IsActive
                     && o.SelfRating != null && o.ManagerRating != null)
            .Select(o => Math.Abs(o.SelfRating!.Value - o.ManagerRating!.Value))
            .ToListAsync();

        return Ok(new TeamRatingGapDto(
            gaps.Count == 0 ? null : Math.Round(gaps.Average(), 2),
            gaps.Count));
    }

    [HttpPut("objectives/{id:int}/self")]
    public async Task<IActionResult> SaveSelfEvaluation(int id, SelfEvaluationDto dto)
    {
        var employeeCode = await GetMyEmployeeCodeAsync();
        if (employeeCode == null) return Unauthorized();

        if (dto.Rating < 1 || dto.Rating > 5)
            return BadRequest(new { title = "Rating must be between 1 and 5" });

        var objective = await _context.Objectives
            .FirstOrDefaultAsync(o => o.Id == id && o.EmployeeCode == employeeCode);

        if (objective == null)
            return NotFound(new { title = "Objective not found" });

        if (objective.Status != ObjectiveStatus.Approved)
            return BadRequest(new { title = "Only approved objectives can be evaluated" });

        if (objective.EvaluationStatus != EvaluationStatus.NotRated)
            return BadRequest(new { title = "You already rated this objective" });

        objective.SelfRating = dto.Rating;
        objective.EvaluationStatus = EvaluationStatus.PendingManagerReview; 

        await _context.SaveChangesAsync();
        _context.HistoryEntries.Add(new HistoryEntry
        {
            EmployeeCode = employeeCode,
            ObjectiveId = objective.Id,
            ObjectiveTitle = objective.Title,
            Action = HistoryAction.SelfRated,
            ActorEmployeeCode = employeeCode,
            Note = $"Rated {dto.Rating}/5",
            CreatedAt = DateTime.UtcNow,
        });
        await _context.SaveChangesAsync();
        _emails.Notify(PerformanceEmailKind.SelfRated, employeeCode, employeeCode,
            [new PerformanceEmailItem(objective.Title, $"{dto.Rating}/5")]);

        return Ok(await ToDtoAsync(objective.Id));
    }

    [HttpGet("objectives/pending-evaluation")]
    public async Task<IActionResult> GetPendingEvaluation()
    {
        var employeeCode = await GetMyEmployeeCodeAsync();
        if (employeeCode == null) return Unauthorized();

        var list = await _context.Objectives
            .Where(o => o.EmployeeCode == employeeCode
                     && o.Status == ObjectiveStatus.Approved
                     && o.SelfRating == null)
            .Select(o => new { o.Id, o.Title })
            .ToListAsync();

        return Ok(new { count = list.Count, items = list });
    }

    [HttpPut("objectives/{id:int}/review")]
    [Authorize(Policy = "Manager")]
    public async Task<IActionResult> ReviewObjectiveRating(int id, ManagerRatingReviewDto dto)
    {
        var managerCode = await GetMyEmployeeCodeAsync();
        if (managerCode == null) return Unauthorized();

        var objective = await _context.Objectives.FirstOrDefaultAsync(o => o.Id == id);
        if (objective == null)
            return NotFound(new { title = "Objective not found" });

        var isMyTeamMember = await _context.Users
            .AnyAsync(u => u.EmployeeCode == objective.EmployeeCode && u.ManagerCode == managerCode && u.IsActive);

        if (!isMyTeamMember)
            return NotFound(new { title = "Objective not found" });

        if (objective.SelfRating == null)
            return BadRequest(new { title = "The employee has not rated this objective yet" });

        if (objective.EvaluationStatus != EvaluationStatus.PendingManagerReview)
            return BadRequest(new { title = "This objective is not waiting for your review right now" });

        if (dto.Rating.HasValue)
        {
            if (dto.Rating < 1 || dto.Rating > 5)
                return BadRequest(new { title = "Rating must be between 1 and 5" });

            if (string.IsNullOrWhiteSpace(dto.Comment))
                return BadRequest(new { title = "Please write a comment explaining the re-evaluation" });

            objective.ManagerRating = dto.Rating.Value;
            objective.ManagerAccepted = false;
            objective.ManagerComment = dto.Comment.Trim();
            objective.EvaluationStatus = EvaluationStatus.AwaitingEmployeeResponse;

            _context.HistoryEntries.Add(new HistoryEntry
            {
                EmployeeCode = objective.EmployeeCode,
                ObjectiveId = objective.Id,
                ObjectiveTitle = objective.Title,
                Action = HistoryAction.ManagerReEvaluated,
                ActorEmployeeCode = managerCode,
                Note = dto.Comment.Trim(),
                CreatedAt = DateTime.UtcNow,
            });
        }
        else
        {
            objective.ManagerRating = objective.SelfRating;
            objective.ManagerAccepted = true;
            objective.ManagerComment = null; // an older re-evaluation comment no longer applies
            objective.EvaluationStatus = EvaluationStatus.Resolved;

            _context.HistoryEntries.Add(new HistoryEntry
            {
                EmployeeCode = objective.EmployeeCode,
                ObjectiveId = objective.Id,
                ObjectiveTitle = objective.Title,
                Action = HistoryAction.ManagerApproved,
                ActorEmployeeCode = managerCode,
                CreatedAt = DateTime.UtcNow,
            });
        }
        await _context.SaveChangesAsync();
        if (dto.Rating.HasValue)
            _emails.Notify(PerformanceEmailKind.RatingsReEvaluated, objective.EmployeeCode, managerCode,
                [new PerformanceEmailItem(objective.Title, $"your rating {objective.SelfRating}/5, manager's rating {objective.ManagerRating}/5")],
                objective.ManagerComment);
        else
            _emails.Notify(PerformanceEmailKind.RatingsAccepted, objective.EmployeeCode, managerCode,
                [new PerformanceEmailItem(objective.Title, $"{objective.ManagerRating}/5")]);

        return Ok(await ToDtoAsync(objective.Id));
    }
    [HttpPut("objectives/{id:int}/signoff")]
    public async Task<IActionResult> SignOffObjectiveRating(int id)
    {
        var employeeCode = await GetMyEmployeeCodeAsync();
        if (employeeCode == null) return Unauthorized();

        var objective = await _context.Objectives
            .FirstOrDefaultAsync(o => o.Id == id && o.EmployeeCode == employeeCode);

        if (objective == null)
            return NotFound(new { title = "Objective not found" });

        if (objective.EvaluationStatus != EvaluationStatus.AwaitingEmployeeResponse)
            return BadRequest(new { title = "There is nothing to sign off on right now" });

        objective.EvaluationStatus = EvaluationStatus.Resolved;
        await _context.SaveChangesAsync();
        objective.EvaluationStatus = EvaluationStatus.Resolved;

        _context.HistoryEntries.Add(new HistoryEntry
        {
            EmployeeCode = employeeCode,
            ObjectiveId = objective.Id,
            ObjectiveTitle = objective.Title,
            Action = HistoryAction.EmployeeSignedOff,
            ActorEmployeeCode = employeeCode,
            CreatedAt = DateTime.UtcNow,
        });
        await _context.SaveChangesAsync();
        _emails.Notify(PerformanceEmailKind.SignedOff, employeeCode, employeeCode,
            [new PerformanceEmailItem(objective.Title, $"final rating {objective.ManagerRating}/5")]);
        return Ok(await ToDtoAsync(objective.Id));
    }

    [HttpPut("objectives/{id:int}/request-review")]
    public async Task<IActionResult> RequestReviewOnObjectiveRating(int id, EmployeeReviewRequestDto dto)
    {
        var employeeCode = await GetMyEmployeeCodeAsync();
        if (employeeCode == null) return Unauthorized();

        if (string.IsNullOrWhiteSpace(dto.Message))
            return BadRequest(new { title = "Please write a message explaining what you'd like reviewed" });

        var objective = await _context.Objectives
            .FirstOrDefaultAsync(o => o.Id == id && o.EmployeeCode == employeeCode);

        if (objective == null)
            return NotFound(new { title = "Objective not found" });

        if (objective.EvaluationStatus != EvaluationStatus.AwaitingEmployeeResponse)
            return BadRequest(new { title = "There is nothing to ask for review on right now" });

        objective.EmployeeReviewMessage = dto.Message.Trim();
        objective.EvaluationStatus = EvaluationStatus.PendingManagerReview;
        await _context.SaveChangesAsync();
        objective.EmployeeReviewMessage = dto.Message.Trim();
        objective.EvaluationStatus = EvaluationStatus.PendingManagerReview;

        _context.HistoryEntries.Add(new HistoryEntry
        {
            EmployeeCode = employeeCode,
            ObjectiveId = objective.Id,
            ObjectiveTitle = objective.Title,
            Action = HistoryAction.EmployeeRequestedReview,
            ActorEmployeeCode = employeeCode,
            Note = dto.Message.Trim(),
            CreatedAt = DateTime.UtcNow,
        });
        await _context.SaveChangesAsync();
        _emails.Notify(PerformanceEmailKind.ReviewRequested, employeeCode, employeeCode,
            [new PerformanceEmailItem(objective.Title, $"your rating {objective.ManagerRating}/5")], dto.Message.Trim());

        return Ok(await ToDtoAsync(objective.Id));
    }

    // averageGap is null when no objective has both ratings yet (objectiveCount = 0)
    public sealed record TeamRatingGapDto(double? AverageGap, int ObjectiveCount);
}
