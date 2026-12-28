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
            .InCurrentSets(_context)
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

        // only the current set can be rated (an older version stays as it was)
        var objective = await _context.Objectives
            .Where(o => o.Id == id && o.EmployeeCode == employeeCode)
            .InCurrentSets(_context)
            .FirstOrDefaultAsync();

        if (objective == null)
            return NotFound(new { title = "Objective not found" });

        if (objective.Status != ObjectiveStatus.Approved)
            return BadRequest(new { title = "Only approved objectives can be evaluated" });

        if (objective.EvaluationStatus != EvaluationStatus.NotRated)
            return BadRequest(new { title = "You already rated this objective" });

        objective.SelfRating = dto.Rating;
        objective.EvaluationStatus = EvaluationStatus.PendingManagerReview;
        objective.UpdatedAt = DateTime.UtcNow; // newest activity first in My Team / Team Evaluations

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
            [new PerformanceEmailItem(objective.Title, $"{dto.Rating}/5")], version: objective.Version);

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
            .InCurrentSets(_context)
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

        // The manager decides once (approve as-is or re-evaluate). After that ManagerRating is
        // final; a later review request is answered with PUT .../reply, which keeps the rating.
        if (objective.ManagerRating != null)
            return BadRequest(new { title = "The rating is already final. Reply to the employee instead." });

        var comment = string.IsNullOrWhiteSpace(dto.Comment) ? null : dto.Comment.Trim();
        HistoryAction action;
        PerformanceEmailKind emailKind;

        if (dto.Rating.HasValue)
        {
            if (dto.Rating < 1 || dto.Rating > 5)
                return BadRequest(new { title = "Rating must be between 1 and 5" });

            if (comment == null)
                return BadRequest(new { title = "Please write a comment explaining the re-evaluation" });

            objective.ManagerRating = dto.Rating.Value;
            objective.ManagerAccepted = false;
            objective.ManagerComment = comment;
            action = HistoryAction.ManagerReEvaluated;
            emailKind = PerformanceEmailKind.RatingsReEvaluated;
        }
        else
        {
            objective.ManagerRating = objective.SelfRating;
            objective.ManagerAccepted = true;
            objective.ManagerComment = null;
            action = HistoryAction.ManagerApproved;
            emailKind = PerformanceEmailKind.RatingsAccepted;
        }

        // either way the employee closes the loop: sign off, or ask for review
        objective.ManagerReply = null;
        objective.EvaluationStatus = EvaluationStatus.AwaitingEmployeeResponse;
        objective.UpdatedAt = DateTime.UtcNow; // newest activity first in My Team / Team Evaluations
        _context.HistoryEntries.Add(new HistoryEntry
        {
            EmployeeCode = objective.EmployeeCode,
            ObjectiveId = objective.Id,
            ObjectiveTitle = objective.Title,
            Action = action,
            ActorEmployeeCode = managerCode,
            Note = objective.ManagerComment,
            CreatedAt = DateTime.UtcNow,
        });
        await _context.SaveChangesAsync();

        var detail = emailKind == PerformanceEmailKind.RatingsReEvaluated
            ? $"your rating {objective.SelfRating}/5, manager's rating {objective.ManagerRating}/5"
            : $"{objective.ManagerRating}/5";
        _emails.Notify(emailKind, objective.EmployeeCode, managerCode,
            [new PerformanceEmailItem(objective.Title, detail)], objective.ManagerComment, version: objective.Version);

        return Ok(await ToDtoAsync(objective.Id));
    }
    // The manager answers a review request once the rating is final: a message only.
    // ManagerRating and ManagerAccepted stay as they are; the employee can sign off again.
    [HttpPut("objectives/{id:int}/reply")]
    [Authorize(Policy = "Manager")]
    public async Task<IActionResult> ReplyToReview(int id, ManagerReplyDto dto)
    {
        var managerCode = await GetMyEmployeeCodeAsync();
        if (managerCode == null) return Unauthorized();

        if (string.IsNullOrWhiteSpace(dto.Message))
            return BadRequest(new { title = "Please write a reply to the employee" });

        var objective = await _context.Objectives.FirstOrDefaultAsync(o => o.Id == id);
        if (objective == null)
            return NotFound(new { title = "Objective not found" });

        var isMyTeamMember = await _context.Users
            .AnyAsync(u => u.EmployeeCode == objective.EmployeeCode && u.ManagerCode == managerCode && u.IsActive);
        if (!isMyTeamMember)
            return NotFound(new { title = "Objective not found" });

        if (objective.EvaluationStatus != EvaluationStatus.PendingManagerReview)
            return BadRequest(new { title = "This objective is not waiting for your review right now" });

        if (objective.ManagerRating == null)
            return BadRequest(new { title = "Approve or re-evaluate the rating first" });

        var message = dto.Message.Trim();
        objective.ManagerReply = message;
        objective.EvaluationStatus = EvaluationStatus.AwaitingEmployeeResponse;
        objective.UpdatedAt = DateTime.UtcNow; // newest activity first in My Team / Team Evaluations
        _context.HistoryEntries.Add(new HistoryEntry
        {
            EmployeeCode = objective.EmployeeCode,
            ObjectiveId = objective.Id,
            ObjectiveTitle = objective.Title,
            Action = HistoryAction.ManagerReplied,
            ActorEmployeeCode = managerCode,
            Note = message,
            CreatedAt = DateTime.UtcNow,
        });
        await _context.SaveChangesAsync();
        _emails.Notify(PerformanceEmailKind.ManagerReplied, objective.EmployeeCode, managerCode,
            [new PerformanceEmailItem(objective.Title, $"rating stays {objective.ManagerRating}/5")], message, version: objective.Version);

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
        objective.UpdatedAt = DateTime.UtcNow; // newest activity first in My Team / Team Evaluations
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
            [new PerformanceEmailItem(objective.Title, $"final rating {objective.ManagerRating}/5")], version: objective.Version);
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
        objective.UpdatedAt = DateTime.UtcNow; // newest activity first in My Team / Team Evaluations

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
            [new PerformanceEmailItem(objective.Title, $"your rating {objective.ManagerRating}/5")], dto.Message.Trim(), version: objective.Version);

        return Ok(await ToDtoAsync(objective.Id));
    }

    // averageGap is null when no objective has both ratings yet (objectiveCount = 0)
    public sealed record TeamRatingGapDto(double? AverageGap, int ObjectiveCount);
}
