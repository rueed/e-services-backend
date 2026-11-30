using Microsoft.AspNetCore.Mvc;
using PerformanceApi.Data;
using PerformanceApi.Dtos;
using PerformanceApi.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Authorization;
namespace PerformanceApi.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class ObjectivesController : ControllerBase
{
    private readonly AppDbContext _context;

    public ObjectivesController(AppDbContext context)
    {
        _context = context;
    }

    [HttpPost]
    public async Task<IActionResult> Create(CreateObjectiveDto dto)
    {
        var userId = GetUserIdFromContext();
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

        return Ok(objective);
    }

    [HttpGet("mine")]
    public async Task<IActionResult> GetMine()
    {
        var userId = GetUserIdFromContext();
        var objectives = await _context.Objectives.Where(o => o.UserId == userId).ToListAsync();
        return Ok(objectives);
    }

    [HttpPost("{id}/submit")]
    public async Task<IActionResult> Submit(int id)
    {
        var userId = GetUserIdFromContext();

        var objective = await _context.Objectives
            .FirstOrDefaultAsync(o => o.Id == id && o.UserId == userId);

        if (objective == null)
            return NotFound();

        if (objective.Status != ObjectiveStatus.Draft &&
            objective.Status != ObjectiveStatus.Rejected)
            return BadRequest(new { title = "Only Draft or Rejected objectives can be submitted" });

        objective.Status = ObjectiveStatus.PendingApproval;
        objective.RejectionReason = null;
        objective.UpdatedAt = DateTime.UtcNow;

        await _context.SaveChangesAsync();
        return Ok(objective);
    }

    [HttpPatch("{id}/progress")]
    public async Task<IActionResult> UpdateProgress(int id, UpdateProgressDto dto)
    {
        var userId = GetUserIdFromContext();

        var objective = await _context.Objectives
            .FirstOrDefaultAsync(o => o.Id == id && o.UserId == userId);

        if (objective == null)
            return NotFound();

        if (objective.Status != ObjectiveStatus.Approved &&
            objective.Status != ObjectiveStatus.InProgress)
            return BadRequest(new { title = "Progress can only be updated on approved objectives" });

        if (dto.Progress < 0 || dto.Progress > 100)
            return BadRequest(new { title = "Progress must be between 0 and 100" });

        objective.Progress = dto.Progress;
        objective.Status = dto.Progress == 100
            ? ObjectiveStatus.Completed
            : ObjectiveStatus.InProgress;
        objective.UpdatedAt = DateTime.UtcNow;

        await _context.SaveChangesAsync();
        return Ok(objective);
    }

    // GET api/objectives/pending  (a manager sees what his team submitted)
    [HttpGet("pending")]
    [Authorize(Policy = "Manager")]
    public async Task<IActionResult> GetPending()
    {
        var managerId = GetUserIdFromContext();

        var pending = await _context.Objectives
            .Where(o => o.Status == ObjectiveStatus.PendingApproval
                        && _context.Users.Any(u => u.Id == o.UserId && u.ManagerId == managerId))
            .ToListAsync();

        return Ok(pending);
    }

    [HttpPost("{id}/approve")]
    [Authorize(Policy = "Manager")]
    public async Task<IActionResult> Approve(int id)
    {
        var managerId = GetUserIdFromContext();
        var objective = await FindObjectiveOfMyTeam(id, managerId);

        if (objective == null)
            return NotFound();

        if (objective.Status != ObjectiveStatus.PendingApproval)
            return BadRequest(new { title = "Only objectives waiting for approval can be approved" });

        objective.Status = ObjectiveStatus.Approved;
        objective.ReviewedByUserId = managerId;
        objective.RejectionReason = null;
        objective.UpdatedAt = DateTime.UtcNow;

        await _context.SaveChangesAsync();
        return Ok(objective);
    }

    [HttpPost("{id}/reject")]
    [Authorize(Policy = "Manager")]
    public async Task<IActionResult> Reject(int id, RejectObjectiveDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.Reason))
            return BadRequest(new { title = "A rejection reason is required" });

        var managerId = GetUserIdFromContext();
        var objective = await FindObjectiveOfMyTeam(id, managerId);

        if (objective == null)
            return NotFound();

        if (objective.Status != ObjectiveStatus.PendingApproval)
            return BadRequest(new { title = "Only objectives waiting for approval can be rejected" });

        objective.Status = ObjectiveStatus.Rejected;
        objective.ReviewedByUserId = managerId;
        objective.RejectionReason = dto.Reason.Trim();
        objective.UpdatedAt = DateTime.UtcNow;

        await _context.SaveChangesAsync();
        return Ok(objective);
    }

    [HttpGet("team")]
    [Authorize(Policy = "Manager")]
    public async Task<IActionResult> GetTeam()
    {
        var managerId = GetUserIdFromContext();

        var list = await _context.Objectives
            .Where(o => _context.Users.Any(u => u.Id == o.UserId && u.ManagerId == managerId))
            .OrderByDescending(o => o.CreatedAt)
            .ToListAsync();

        return Ok(list);
    }

    // Finds an objective only if its owner reports to this manager
    private async Task<Objective?> FindObjectiveOfMyTeam(int id, int managerId)
    {
        return await _context.Objectives.FirstOrDefaultAsync(o =>
            o.Id == id &&
            _context.Users.Any(u => u.Id == o.UserId && u.ManagerId == managerId));
    }

    // Users are now linked to their manager by ManagerCode (text), not an int ManagerId,
    // so every "who is my manager" check needs this small lookup first.


    private int GetUserIdFromContext()
    {
        var value = User.FindFirst("userId")?.Value;
        return int.TryParse(value, out var id) ? id : 0;
    }
}