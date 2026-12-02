using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PerformanceApi.Data;
using PerformanceApi.Dtos;
using PerformanceApi.Models;

namespace PerformanceApi.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class EvaluationsController : ControllerBase
{
    private readonly AppDbContext _context;

    public EvaluationsController(AppDbContext context)
    {
        _context = context;
    }

    private int GetUserIdFromContext()
    {
        var value = User.FindFirst("userId")?.Value;
        return int.TryParse(value, out var id) ? id : 0;
    }

    private async Task<string?> GetEmployeeCodeAsync(int userId)
    {
        return await _context.Users
            .Where(u => u.Id == userId)
            .Select(u => u.EmployeeCode)
            .FirstOrDefaultAsync();
    }

    [HttpGet("team-members")]
    [Authorize(Policy = "Manager")]
    public async Task<IActionResult> GetTeamMembers()
    {
        var managerId = GetUserIdFromContext();
        var managerCode = await GetEmployeeCodeAsync(managerId);

        var members = await _context.Users
            .Where(u => u.ManagerCode == managerCode && u.IsActive)
            .Select(u => new { u.Id, u.FullName })
            .ToListAsync();

        return Ok(members);
    }

    [HttpPost]
    [Authorize(Policy = "Manager")]
    public async Task<IActionResult> Create(CreateEvaluationDto dto)
    {
        var managerId = GetUserIdFromContext();
        var managerCode = await GetEmployeeCodeAsync(managerId);

        if (string.IsNullOrWhiteSpace(dto.Period))
            return BadRequest(new { title = "Period is required" });

        if (dto.Score < 0 || dto.Score > 100)
            return BadRequest(new { title = "Score must be between 0 and 100" });

        var isMyTeamMember = await _context.Users
            .AnyAsync(u => u.Id == dto.UserId && u.ManagerCode == managerCode);

        if (!isMyTeamMember)
            return BadRequest(new { title = "This employee is not in your team" });

        var evaluation = new Evaluation
        {
            UserId = dto.UserId,
            ManagerId = managerId,
            Period = dto.Period.Trim(),
            Score = dto.Score,
            Comment = dto.Comment.Trim(),
            CreatedAt = DateTime.UtcNow
        };

        _context.Evaluations.Add(evaluation);
        await _context.SaveChangesAsync();

        return Ok(evaluation);
    }

    [HttpGet("mine")]
    public async Task<IActionResult> GetMine()
    {
        var userId = GetUserIdFromContext();

        var list = await _context.Evaluations
            .Where(e => e.UserId == userId)
            .OrderByDescending(e => e.CreatedAt)
            .ToListAsync();

        return Ok(list);
    }

    [HttpGet("team")]
    [Authorize(Policy = "Manager")]
    public async Task<IActionResult> GetTeam()
    {
        var managerId = GetUserIdFromContext();

        var list = await _context.Evaluations
            .Where(e => e.ManagerId == managerId)
            .OrderByDescending(e => e.CreatedAt)
            .ToListAsync();

        return Ok(list);
    }

    [HttpPut("objectives/{id:int}/self")]
    public async Task<IActionResult> SaveSelfEvaluation(int id, SelfEvaluationDto dto)
    {
        var userId = GetUserIdFromContext();

        if (dto.Rating < 1 || dto.Rating > 5)
            return BadRequest(new { title = "Rating must be between 1 and 5" });

        if (string.IsNullOrWhiteSpace(dto.Text))
            return BadRequest(new { title = "Write your evaluation first" });

        if (dto.Text.Length > 2000)
            return BadRequest(new { title = "Evaluation is too long (max 2000 characters)" });

        var objective = await _context.Objectives
            .FirstOrDefaultAsync(o => o.Id == id && o.UserId == userId);

        if (objective == null)
            return NotFound(new { title = "Objective not found" });

        if (objective.Status != ObjectiveStatus.Approved)
            return BadRequest(new { title = "Only approved objectives can be evaluated" });

        objective.SelfRating = dto.Rating;
        objective.SelfEvaluation = dto.Text.Trim();
        objective.SelfEvaluatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync();

        return Ok(objective);
    }

    [HttpGet("objectives/pending-evaluation")]
    public async Task<IActionResult> GetPendingEvaluation()
    {
        var userId = GetUserIdFromContext();

        var list = await _context.Objectives
            .Where(o => o.UserId == userId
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
        var managerId = GetUserIdFromContext();
        var managerCode = await GetEmployeeCodeAsync(managerId);

        var objective = await _context.Objectives.FirstOrDefaultAsync(o => o.Id == id);
        if (objective == null)
            return NotFound(new { title = "Objective not found" });

        var isMyTeamMember = await _context.Users
            .AnyAsync(u => u.Id == objective.UserId && u.ManagerCode == managerCode && u.IsActive);

        if (!isMyTeamMember)
            return NotFound(new { title = "Objective not found" });

        if (objective.SelfRating == null)
            return BadRequest(new { title = "The employee has not rated this objective yet" });

        if (dto.Rating.HasValue)
        {
            if (dto.Rating < 1 || dto.Rating > 5)
                return BadRequest(new { title = "Rating must be between 1 and 5" });

            objective.ManagerRating = dto.Rating.Value;
            objective.ManagerAccepted = false;
        }
        else
        {
            objective.ManagerRating = objective.SelfRating;
            objective.ManagerAccepted = true;
        }

        await _context.SaveChangesAsync();

        return Ok(objective);
    }
}