using Microsoft.AspNetCore.Mvc;
using PerformanceApi.Data;
using PerformanceApi.Authorization;
using PerformanceApi.Dtos;
using PerformanceApi.Models;
using PerformanceApi.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Authorization;
namespace PerformanceApi.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize(Policy = ServiceEnabledRequirement.PerformancePolicy)]
public class ObjectivesController : ControllerBase
{
    private readonly AppDbContext _context;
    private readonly PerformanceEmailNotifier _emails;

    private const int MinObjectives = 3;

    public ObjectivesController(AppDbContext context, PerformanceEmailNotifier emails)
    {
        _context = context;
        _emails = emails;
    }

    private static IEnumerable<PerformanceEmailItem> Titles(IEnumerable<Objective> objectives) =>
        objectives.Select(o => new PerformanceEmailItem(o.Title));

    [HttpPost]
    public async Task<IActionResult> Create(CreateObjectiveDto dto)
    {
        var employeeCode = await GetMyEmployeeCodeAsync();
        if (employeeCode == null) return Unauthorized();

        var alreadySubmitted = await _context.Objectives
            .AnyAsync(o => o.EmployeeCode == employeeCode && o.Status != ObjectiveStatus.Draft);
        if (alreadySubmitted)
            return BadRequest(new { title = "You already submitted your objectives, so you cannot add new ones" });

        var objective = new Objective
        {
            Title = dto.Title,
            Description = dto.Description,
            StartDate = dto.StartDate,
            EndDate = dto.EndDate,
            EmployeeCode = employeeCode,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        _context.Objectives.Add(objective);
        
        await _context.SaveChangesAsync();
        
        _context.HistoryEntries.Add(new HistoryEntry
        {
            EmployeeCode = employeeCode,
            ObjectiveId = objective.Id,
            ObjectiveTitle = objective.Title,
            Action = HistoryAction.Created,
            ActorEmployeeCode = employeeCode,
            CreatedAt = DateTime.UtcNow,
        });
        await _context.SaveChangesAsync();

        return Ok(await ToDtoAsync(objective.Id));
    }

    [HttpPut("{id}")]
    public async Task<IActionResult> Update(int id, CreateObjectiveDto dto)
    {
        var employeeCode = await GetMyEmployeeCodeAsync();
        if (employeeCode == null) return Unauthorized();

        var objective = await _context.Objectives
            .FirstOrDefaultAsync(o => o.Id == id && o.EmployeeCode == employeeCode);

        if (objective == null)
            return NotFound();

        if (objective.Status != ObjectiveStatus.Draft &&
            objective.Status != ObjectiveStatus.Rejected)
            return BadRequest(new { title = "Only Draft or Rejected objectives can be edited" });

        objective.Title = dto.Title;
        objective.Description = dto.Description;
        objective.StartDate = dto.StartDate;
        objective.EndDate = dto.EndDate;
        objective.UpdatedAt = DateTime.UtcNow;

        await _context.SaveChangesAsync();
        return Ok(await ToDtoAsync(objective.Id));
    }

    [HttpGet("mine")]
    public async Task<IActionResult> GetMine()
    {
        var employeeCode = await GetMyEmployeeCodeAsync();
        if (employeeCode == null) return Unauthorized();
        var objectives = await _context.Objectives
            .Where(o => o.EmployeeCode == employeeCode)
            .Select(ObjectiveDto.Projection)
            .ToListAsync();
        return Ok(objectives);
    }

    [HttpPost("submit-drafts")]
    [Authorize(Policy = ServiceSubmissionRequirement.PerformancePolicy)]
    public async Task<IActionResult> SubmitDrafts(SubmitObjectivesDto dto)
    {
        var employeeCode = await GetMyEmployeeCodeAsync();
        if (employeeCode == null) return Unauthorized();

        var alreadySubmitted = await _context.Objectives
            .AnyAsync(o => o.EmployeeCode == employeeCode && o.Status != ObjectiveStatus.Draft);
        if (alreadySubmitted)
            return BadRequest(new { title = "You already submitted your objectives" });

        var ids = dto.Ids.Distinct().ToList();
        if (ids.Count < MinObjectives)
            return BadRequest(new { title = $"You need at least {MinObjectives} objectives to submit" });

        var chosen = await _context.Objectives
            .Where(o => o.EmployeeCode == employeeCode && ids.Contains(o.Id))
            .ToListAsync();

        if (chosen.Count != ids.Count)
            return BadRequest(new { title = "Some of the objectives were not found" });

        foreach (var objective in chosen)
        {
            objective.Status = ObjectiveStatus.PendingApproval;
            objective.RejectionReason = null;
            objective.UpdatedAt = DateTime.UtcNow;

            _context.HistoryEntries.Add(new HistoryEntry
            {
                EmployeeCode = employeeCode,
                ObjectiveId = objective.Id,
                ObjectiveTitle = objective.Title,
                Action = HistoryAction.Submitted,
                ActorEmployeeCode = employeeCode,
                CreatedAt = DateTime.UtcNow,
            });
        }

        await _context.SaveChangesAsync();
        // one email to the manager for the whole batch (sent in the background, never fails the request)
        _emails.Notify(PerformanceEmailKind.ObjectivesSubmitted, employeeCode, employeeCode, Titles(chosen));
        return Ok(await _context.Objectives
            .Where(o => o.EmployeeCode == employeeCode && ids.Contains(o.Id))
            .Select(ObjectiveDto.Projection)
            .ToListAsync());
    }

    [HttpPost("resubmit-rejected")]
    [Authorize(Policy = ServiceSubmissionRequirement.PerformancePolicy)]
    public async Task<IActionResult> ResubmitRejected()
    {
        var employeeCode = await GetMyEmployeeCodeAsync();
        if (employeeCode == null) return Unauthorized();

        var rejected = await _context.Objectives
            .Where(o => o.EmployeeCode == employeeCode && o.Status == ObjectiveStatus.Rejected)
            .ToListAsync();

        if (rejected.Count == 0)
            return BadRequest(new { title = "You have no rejected objectives to resubmit" });

        foreach (var objective in rejected)
        {
            objective.Status = ObjectiveStatus.PendingApproval;
            objective.RejectionReason = null;
            objective.UpdatedAt = DateTime.UtcNow;

            _context.HistoryEntries.Add(new HistoryEntry
            {
                EmployeeCode = employeeCode,
                ObjectiveId = objective.Id,
                ObjectiveTitle = objective.Title,
                Action = HistoryAction.Submitted,
                ActorEmployeeCode = employeeCode,
                CreatedAt = DateTime.UtcNow,
            });
        }

        await _context.SaveChangesAsync();
        _emails.Notify(PerformanceEmailKind.ObjectivesResubmitted, employeeCode, employeeCode, Titles(rejected));
        return Ok();
    }

    [HttpGet("team")]
    [Authorize(Policy = "Manager")]
    public async Task<IActionResult> GetTeam()
    {
        var managerCode = await GetMyEmployeeCodeAsync();
        if (managerCode == null) return Unauthorized();

        var list = await _context.Objectives
            .Where(o => o.User!.ManagerCode == managerCode && o.User.IsActive)
            .OrderByDescending(o => o.CreatedAt)
            .Select(ObjectiveDto.Projection)
            .ToListAsync();

        return Ok(list);
    }

    [HttpPost("team/{userId:int}/approve")]
    [Authorize(Policy = "Manager")]
    public async Task<IActionResult> ApproveTeamMember(int userId)
    {
        var managerCode = await GetMyEmployeeCodeAsync();
        var employeeCode = managerCode == null ? null : await TeamMemberCodeAsync(userId, managerCode);
        if (managerCode == null || employeeCode == null)
            return NotFound(new { title = "This employee is not in your team" });

        var pending = await _context.Objectives
            .Where(o => o.EmployeeCode == employeeCode && o.Status == ObjectiveStatus.PendingApproval)
            .ToListAsync();

        if (pending.Count == 0)
            return BadRequest(new { title = "This employee has no objectives waiting for approval" });

        foreach (var objective in pending)
        {
            objective.Status = ObjectiveStatus.Approved;
            objective.RejectionReason = null;
            objective.ReviewedByEmployeeCode = managerCode;
            objective.UpdatedAt = DateTime.UtcNow;

            _context.HistoryEntries.Add(new HistoryEntry
            {
                EmployeeCode = employeeCode,
                ObjectiveId = objective.Id,
                ObjectiveTitle = objective.Title,
                Action = HistoryAction.Approved,
                ActorEmployeeCode = managerCode,
                CreatedAt = DateTime.UtcNow,
            });
        }

        await _context.SaveChangesAsync();
        _emails.Notify(PerformanceEmailKind.ObjectivesApproved, employeeCode, managerCode, Titles(pending));
        return Ok();
    }

    [HttpPost("team/{userId:int}/reject")]
    [Authorize(Policy = "Manager")]
    public async Task<IActionResult> RejectTeamMember(int userId, RejectTeamMemberDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.Reason))
            return BadRequest(new { title = "Please write the reason for rejecting" });

        var managerCode = await GetMyEmployeeCodeAsync();
        var employeeCode = managerCode == null ? null : await TeamMemberCodeAsync(userId, managerCode);
        if (managerCode == null || employeeCode == null)
            return NotFound(new { title = "This employee is not in your team" });

        var pending = await _context.Objectives
            .Where(o => o.EmployeeCode == employeeCode && o.Status == ObjectiveStatus.PendingApproval)
            .ToListAsync();

        if (pending.Count == 0)
            return BadRequest(new { title = "This employee has no objectives waiting for approval" });

        foreach (var objective in pending)
        {
            objective.Status = ObjectiveStatus.Rejected;
            objective.RejectionReason = dto.Reason.Trim();
            objective.ReviewedByEmployeeCode = managerCode;
            objective.UpdatedAt = DateTime.UtcNow;

            _context.HistoryEntries.Add(new HistoryEntry
            {
                EmployeeCode = employeeCode,
                ObjectiveId = objective.Id,
                ObjectiveTitle = objective.Title,
                Action = HistoryAction.Rejected,
                ActorEmployeeCode = managerCode,
                Note = dto.Reason.Trim(),
                CreatedAt = DateTime.UtcNow,
            });
        }

        await _context.SaveChangesAsync();
        _emails.Notify(PerformanceEmailKind.ObjectivesRejected, employeeCode, managerCode, Titles(pending), dto.Reason.Trim());
        return Ok();
    }

    // The route still takes the employee's numeric id (that is what the frontend sends);
    // it is turned into their EmployeeCode, which is what the tables store.
    // Returns null when the employee is not an active member of this manager's team.
    private Task<string?> TeamMemberCodeAsync(int employeeId, string managerCode) =>
        _context.Users
            .Where(u => u.Id == employeeId && u.ManagerCode == managerCode && u.IsActive)
            .Select(u => u.EmployeeCode)
            .FirstOrDefaultAsync();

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
}
