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
        var employeeCode = await GetEmployeeCodeAsync(GetUserIdFromContext());
        if (employeeCode == null) return Unauthorized();
        return Ok(await LoadHistory(employeeCode));
    }

    // A manager viewing a team member's history, or HR viewing anyone's.
    // The route keeps the numeric user id (what the frontend sends); the history
    // table itself is keyed by EmployeeCode.
    [HttpGet("user/{userId:int}")]
    public async Task<IActionResult> GetForUser(int userId)
    {
        var requesterId = GetUserIdFromContext();

        var employee = await _context.Users
            .Where(u => u.Id == userId)
            .Select(u => new { u.EmployeeCode, u.ManagerCode })
            .FirstOrDefaultAsync();

        if (requesterId != userId)
        {
            // HR = an account with the Admin role (same convention as HrController)
            var isHr = User.IsInRole("Admin");

            if (!isHr)
            {
                var managerCode = await GetEmployeeCodeAsync(requesterId);
                if (employee == null || managerCode == null || employee.ManagerCode != managerCode)
                    return Forbid();
            }
        }

        // an id that matches nobody simply has no history (same answer as before)
        if (employee == null) return Ok(new List<HistoryEntryDto>());
        return Ok(await LoadHistory(employee.EmployeeCode));
    }

    private async Task<List<HistoryEntryDto>> LoadHistory(string employeeCode)
    {
        var entries = await _context.HistoryEntries
            .Where(h => h.EmployeeCode == employeeCode)
            .OrderByDescending(h => h.CreatedAt)
            .Select(h => new
            {
                h.Id, h.CreatedAt, h.Action, h.ObjectiveTitle, h.Note, h.ActorEmployeeCode,
                ActorName = h.Actor!.FullName,
                YearName = h.Objective == null ? null : h.Objective.PerformanceYear!.Name,
                Version = h.Objective == null ? (int?)null : h.Objective.Version,
                Weight = h.Objective == null ? null : h.Objective.Weight,
            })
            .ToListAsync();

        return entries.Select(e => new HistoryEntryDto
        {
            Id = e.Id,
            // stored in UTC: mark it, so the JSON ends with Z and the browser converts it
            CreatedAt = DateTime.SpecifyKind(e.CreatedAt, DateTimeKind.Utc),
            Action = e.Action.ToString(),
            ObjectiveTitle = e.ObjectiveTitle,
            ActorName = string.IsNullOrEmpty(e.ActorName) ? "Unknown" : e.ActorName,
            ActorIsSelf = e.ActorEmployeeCode == employeeCode,
            Note = e.Note,
            YearName = e.YearName,
            Version = e.Version,
            Weight = e.Weight,
        }).ToList();
    }
}
