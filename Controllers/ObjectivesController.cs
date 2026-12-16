using Microsoft.AspNetCore.Mvc;
using PerformanceApi.Data;
using PerformanceApi.Authorization;
using PerformanceApi.Dtos;
using PerformanceApi.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Authorization;
namespace PerformanceApi.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize(Policy = ServiceEnabledRequirement.PerformancePolicy)]
public class ObjectivesController : ControllerBase
{
    private readonly AppDbContext _context;

    private const int MinObjectives = 3;

    public ObjectivesController(AppDbContext context)
    {
        _context = context;
    }

    [HttpPost]
    public async Task<IActionResult> Create(CreateObjectiveDto dto)
    {
        var userId = GetUserIdFromContext();

        var alreadySubmitted = await _context.Objectives
            .AnyAsync(o => o.UserId == userId && o.Status != ObjectiveStatus.Draft);
        if (alreadySubmitted)
            return BadRequest(new { title = "You already submitted your objectives, so you cannot add new ones" });

        var objective = new Objective
        {
            Title = dto.Title,
            Description = dto.Description,
            StartDate = dto.StartDate,
            EndDate = dto.EndDate,
            UserId = userId,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        _context.Objectives.Add(objective);
        
        await _context.SaveChangesAsync();
        
        _context.HistoryEntries.Add(new HistoryEntry
        {
            UserId = userId,
            ObjectiveId = objective.Id,
            ObjectiveTitle = objective.Title,
            Action = HistoryAction.Created,
            ActorUserId = userId,
            CreatedAt = DateTime.UtcNow,
        });
        await _context.SaveChangesAsync();


        return Ok(objective);
    }

    [HttpPut("{id}")]
    public async Task<IActionResult> Update(int id, CreateObjectiveDto dto)
    {
        var userId = GetUserIdFromContext();

        var objective = await _context.Objectives
            .FirstOrDefaultAsync(o => o.Id == id && o.UserId == userId);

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
        return Ok(objective);
    }

    [HttpGet("mine")]
    public async Task<IActionResult> GetMine()
    {
        var userId = GetUserIdFromContext();
        var objectives = await _context.Objectives.Where(o => o.UserId == userId).ToListAsync();
        return Ok(objectives);
    }

    [HttpPost("submit-drafts")]
    [Authorize(Policy = ServiceSubmissionRequirement.PerformancePolicy)]
    public async Task<IActionResult> SubmitDrafts(SubmitObjectivesDto dto)
    {
        var userId = GetUserIdFromContext();

        var alreadySubmitted = await _context.Objectives
            .AnyAsync(o => o.UserId == userId && o.Status != ObjectiveStatus.Draft);
        if (alreadySubmitted)
            return BadRequest(new { title = "You already submitted your objectives" });

        var ids = dto.Ids.Distinct().ToList();
        if (ids.Count < MinObjectives)
            return BadRequest(new { title = $"You need at least {MinObjectives} objectives to submit" });

        var chosen = await _context.Objectives
            .Where(o => o.UserId == userId && ids.Contains(o.Id))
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
                UserId = userId,
                ObjectiveId = objective.Id,
                ObjectiveTitle = objective.Title,
                Action = HistoryAction.Submitted,
                ActorUserId = userId,
                CreatedAt = DateTime.UtcNow,
            });
        }

        await _context.SaveChangesAsync();
        return Ok(chosen);
    }

    [HttpPost("resubmit-rejected")]
    [Authorize(Policy = ServiceSubmissionRequirement.PerformancePolicy)]
    public async Task<IActionResult> ResubmitRejected()
    {
        var userId = GetUserIdFromContext();

        var rejected = await _context.Objectives
            .Where(o => o.UserId == userId && o.Status == ObjectiveStatus.Rejected)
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
                UserId = userId,
                ObjectiveId = objective.Id,
                ObjectiveTitle = objective.Title,
                Action = HistoryAction.Submitted,
                ActorUserId = userId,
                CreatedAt = DateTime.UtcNow,
            });
        }

        await _context.SaveChangesAsync();
        return Ok();
    }

    [HttpGet("team")]
    [Authorize(Policy = "Manager")]
    public async Task<IActionResult> GetTeam()
    {
        var managerId = GetUserIdFromContext();

        var managerCode = await _context.Users
            .Where(u => u.Id == managerId)
            .Select(u => u.EmployeeCode)
            .FirstOrDefaultAsync();

        var list = await _context.Objectives
            .Where(o => _context.Users.Any(u => u.Id == o.UserId && u.ManagerCode == managerCode && u.IsActive))
            .OrderByDescending(o => o.CreatedAt)
            .ToListAsync();

        return Ok(list);
    }

    [HttpPost("team/{userId:int}/approve")]
    [Authorize(Policy = "Manager")]
    public async Task<IActionResult> ApproveTeamMember(int userId)
    {
        var managerId = GetUserIdFromContext();
        if (!await IsInMyTeam(userId, managerId))
            return NotFound(new { title = "This employee is not in your team" });

        var pending = await _context.Objectives
            .Where(o => o.UserId == userId && o.Status == ObjectiveStatus.PendingApproval)
            .ToListAsync();

        if (pending.Count == 0)
            return BadRequest(new { title = "This employee has no objectives waiting for approval" });

        foreach (var objective in pending)
        {
            objective.Status = ObjectiveStatus.Approved;
            objective.RejectionReason = null;
            objective.ReviewedByUserId = managerId;
            objective.UpdatedAt = DateTime.UtcNow;

            _context.HistoryEntries.Add(new HistoryEntry
            {
                UserId = userId,
                ObjectiveId = objective.Id,
                ObjectiveTitle = objective.Title,
                Action = HistoryAction.Approved,
                ActorUserId = managerId,
                CreatedAt = DateTime.UtcNow,
            });
        }

        await _context.SaveChangesAsync();
        return Ok();
    }

    [HttpPost("team/{userId:int}/reject")]
    [Authorize(Policy = "Manager")]
    public async Task<IActionResult> RejectTeamMember(int userId, RejectTeamMemberDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.Reason))
            return BadRequest(new { title = "Please write the reason for rejecting" });

        var managerId = GetUserIdFromContext();
        if (!await IsInMyTeam(userId, managerId))
            return NotFound(new { title = "This employee is not in your team" });

        var pending = await _context.Objectives
            .Where(o => o.UserId == userId && o.Status == ObjectiveStatus.PendingApproval)
            .ToListAsync();

        if (pending.Count == 0)
            return BadRequest(new { title = "This employee has no objectives waiting for approval" });

        foreach (var objective in pending)
        {
            objective.Status = ObjectiveStatus.Rejected;
            objective.RejectionReason = dto.Reason.Trim();
            objective.ReviewedByUserId = managerId;
            objective.UpdatedAt = DateTime.UtcNow;

            _context.HistoryEntries.Add(new HistoryEntry
            {
                UserId = userId,
                ObjectiveId = objective.Id,
                ObjectiveTitle = objective.Title,
                Action = HistoryAction.Rejected,
                ActorUserId = managerId,
                Note = dto.Reason.Trim(),
                CreatedAt = DateTime.UtcNow,
            });
        }

        await _context.SaveChangesAsync();
        return Ok();
    }

    private async Task<bool> IsInMyTeam(int employeeId, int managerId)
    {
        var managerCode = await _context.Users
            .Where(u => u.Id == managerId)
            .Select(u => u.EmployeeCode)
            .FirstOrDefaultAsync();

        if (managerCode == null) return false;

        return await _context.Users.AnyAsync(u =>
            u.Id == employeeId && u.ManagerCode == managerCode && u.IsActive);
    }

    private int GetUserIdFromContext()
    {
        var value = User.FindFirst("userId")?.Value;
        return int.TryParse(value, out var id) ? id : 0;
    }
}
