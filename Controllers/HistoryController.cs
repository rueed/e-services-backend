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
public class HistoryController : ControllerBase
{
    private readonly AppDbContext _context;

    public HistoryController(AppDbContext context)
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

    // Your own history
    [HttpGet("mine")]
    public async Task<IActionResult> GetMine()
    {
        var userId = GetUserIdFromContext();
        return Ok(await LoadHistory(userId));
    }

    // A manager viewing a team member's history, or HR viewing anyone's
    [HttpGet("user/{userId:int}")]
    public async Task<IActionResult> GetForUser(int userId)
    {
        var requesterId = GetUserIdFromContext();

        if (requesterId == userId)
            return Ok(await LoadHistory(userId));

        // HR = an account with the Admin role (same convention as HrController)
        var isHr = User.IsInRole("Admin");

        if (!isHr)
        {
            var managerCode = await GetEmployeeCodeAsync(requesterId);
            var isMyTeamMember = await _context.Users
                .AnyAsync(u => u.Id == userId && u.ManagerCode == managerCode);

            if (!isMyTeamMember)
                return Forbid();
        }

        return Ok(await LoadHistory(userId));
    }

    private async Task<List<HistoryEntryDto>> LoadHistory(int userId)
    {
        var entries = await _context.HistoryEntries
            .Where(h => h.UserId == userId)
            .OrderByDescending(h => h.CreatedAt)
            .ToListAsync();

        var actorIds = entries.Select(e => e.ActorUserId).Distinct().ToList();
        var actorNames = await _context.Users
            .Where(u => actorIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.FullName);

        return entries.Select(e => new HistoryEntryDto
        {
            Id = e.Id,
            // stored in UTC: mark it, so the JSON ends with Z and the browser converts it
            CreatedAt = DateTime.SpecifyKind(e.CreatedAt, DateTimeKind.Utc),
            Action = e.Action.ToString(),
            ObjectiveTitle = e.ObjectiveTitle,
            ActorName = actorNames.TryGetValue(e.ActorUserId, out var name) ? name : "Unknown",
            ActorIsSelf = e.ActorUserId == userId,
            Note = e.Note,
        }).ToList();
    }
}