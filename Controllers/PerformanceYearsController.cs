using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PerformanceApi.Data;
using PerformanceApi.Dtos;
using PerformanceApi.Models;
using PerformanceApi.Services;

namespace PerformanceApi.Controllers;

// Settings > Year Setup (HR only). A year is a start and end date; the year whose dates
// contain today is the current one, so years may not overlap. A year that already has
// objectives cannot be deleted. Settings > Assessment Setup sets the year's two evaluation
// windows (PUT {id}/assessment-windows); they always stay inside the year's dates.
// The rules that use them are in EvaluationWindows.
[ApiController]
[Route("api/performance-years")]
[Authorize(Roles = "Admin")]
public class PerformanceYearsController(AppDbContext context) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> GetAll()
    {
        var today = ObjectiveCycle.Today;
        var years = await context.PerformanceYears.AsNoTracking()
            .OrderByDescending(y => y.StartDate)
            .Select(y => new
            {
                y.Id, y.Name, y.StartDate, y.EndDate,
                y.SelfAssessmentStart, y.SelfAssessmentEnd, y.ManagerAssessmentStart, y.ManagerAssessmentEnd,
                IsCurrent = y.StartDate <= today && y.EndDate >= today,
                ObjectiveCount = context.Objectives.Count(o => o.PerformanceYearId == y.Id),
                // objectives the manager rated alone after a missed self deadline: these depend
                // on the windows, so the windows can't be removed any more
                MissedCount = context.Objectives.Count(o => o.PerformanceYearId == y.Id && o.SelfRatingMissed),
            })
            .ToListAsync();
        return Ok(years);
    }

    [HttpPost]
    public async Task<IActionResult> Create(PerformanceYearDto dto)
    {
        var problem = await ValidateAsync(dto, null);
        if (problem != null) return BadRequest(new { title = problem });

        var year = new PerformanceYear
        {
            Name = dto.Name.Trim(),
            StartDate = dto.StartDate.Date,
            EndDate = dto.EndDate.Date,
            CreatedAt = DateTime.UtcNow,
        };
        context.PerformanceYears.Add(year);
        await context.SaveChangesAsync();
        return Ok(new { year.Id, year.Name, year.StartDate, year.EndDate });
    }

    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int id, PerformanceYearDto dto)
    {
        var year = await context.PerformanceYears.FindAsync(id);
        if (year == null) return NotFound(new { title = "Year not found" });

        var problem = await ValidateAsync(dto, id);
        // the assessment windows must still fit inside the new dates
        problem ??= EvaluationWindows.ValidateWindows(dto.StartDate.Date, dto.EndDate.Date,
            year.SelfAssessmentStart, year.SelfAssessmentEnd, year.ManagerAssessmentStart, year.ManagerAssessmentEnd) is { } windows
            ? $"{windows}. Change the assessment windows first (Assessment Setup)." : null;
        if (problem != null) return BadRequest(new { title = problem });

        year.Name = dto.Name.Trim();
        year.StartDate = dto.StartDate.Date;
        year.EndDate = dto.EndDate.Date;
        await context.SaveChangesAsync();
        return Ok(new { year.Id, year.Name, year.StartDate, year.EndDate });
    }

    // PUT api/performance-years/{id}/assessment-windows: all four dates, or all empty to clear them
    [HttpPut("{id:int}/assessment-windows")]
    public async Task<IActionResult> SetAssessmentWindows(int id, AssessmentWindowsDto dto)
    {
        var year = await context.PerformanceYears.FindAsync(id);
        if (year == null) return NotFound(new { title = "Year not found" });

        var problem = EvaluationWindows.ValidateWindows(year, dto);
        if (problem != null) return BadRequest(new { title = problem });
        if (dto.SelfAssessmentStart == null && await context.Objectives.AnyAsync(o => o.PerformanceYearId == id && o.SelfRatingMissed))
            return BadRequest(new { title = "Managers already rated objectives after a missed self-assessment deadline in this year, so the windows can't be removed" });

        year.SelfAssessmentStart = dto.SelfAssessmentStart?.Date;
        year.SelfAssessmentEnd = dto.SelfAssessmentEnd?.Date;
        year.ManagerAssessmentStart = dto.ManagerAssessmentStart?.Date;
        year.ManagerAssessmentEnd = dto.ManagerAssessmentEnd?.Date;
        await context.SaveChangesAsync();
        return Ok(new
        {
            year.Id, year.Name,
            year.SelfAssessmentStart, year.SelfAssessmentEnd, year.ManagerAssessmentStart, year.ManagerAssessmentEnd,
        });
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id)
    {
        var year = await context.PerformanceYears.FindAsync(id);
        if (year == null) return NotFound(new { title = "Year not found" });

        if (await context.Objectives.AnyAsync(o => o.PerformanceYearId == id))
            return BadRequest(new { title = "This year already has objectives, so it cannot be deleted" });

        context.PerformanceYears.Remove(year);
        await context.SaveChangesAsync();
        return NoContent();
    }

    private async Task<string?> ValidateAsync(PerformanceYearDto dto, int? id)
    {
        var name = dto.Name?.Trim() ?? "";
        if (name.Length == 0) return "Please write a name for the year";
        if (name.Length > 50) return "The name can be at most 50 characters";
        if (dto.StartDate == default || dto.EndDate == default) return "Please choose a start and an end date";

        var start = dto.StartDate.Date;
        var end = dto.EndDate.Date;
        if (end <= start) return "The end date must be after the start date";

        if (await context.PerformanceYears.AnyAsync(y => y.Id != id && y.Name == name))
            return $"There is already a year called {name}";

        var overlap = await context.PerformanceYears
            .Where(y => y.Id != id && y.StartDate <= end && y.EndDate >= start)
            .Select(y => y.Name)
            .FirstOrDefaultAsync();
        return overlap == null ? null : $"These dates overlap with {overlap}";
    }
}
