using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using PerformanceApi.Data;
using PerformanceApi.Dtos;
using PerformanceApi.Services;
using System.Security.Claims;

namespace PerformanceApi.Controllers;

[ApiController]
[Authorize]
[Route("api/overtime-periods")]
public class OvertimePeriodsController(
    OvertimePeriodService periods, AppDbContext db, IAuthorizationService authorization) : ControllerBase, IAsyncActionFilter
{
    [AttributeUsage(AttributeTargets.Method)]
    private sealed class RequiresPeriodManagementAttribute : Attribute { }

    private int CurrentUserId { get; set; }

    async Task IAsyncActionFilter.OnActionExecutionAsync(
        ActionExecutingContext context, ActionExecutionDelegate next)
    {
        if (!int.TryParse(User.FindFirstValue("userId"), out var userId))
        {
            context.Result = Unauthorized();
            return;
        }

        if (context.ActionDescriptor.EndpointMetadata.OfType<RequiresPeriodManagementAttribute>().Any()
            && !await CanManagePeriodsAsync(userId))
        {
            context.Result = Forbid();
            return;
        }

        CurrentUserId = userId;
        await next();
    }

    private async Task<bool> CanManagePeriodsAsync(int userId)
    {
        if (User.IsInRole(AccountRoles.Admin))
            return true;

        if (!(await authorization.AuthorizeAsync(User, "Manager")).Succeeded)
            return false;

        var department = await db.Users
            .Where(u => u.Id == userId && u.IsActive && !u.IsDeleted)
            .Select(u => u.Department == null ? null : u.Department.Name)
            .SingleOrDefaultAsync();

        return department?.Trim().ToLowerInvariant() is "hr" or "human resources";
    }

    [RequiresPeriodManagement]
    [HttpGet]
    public async Task<IActionResult> GetPeriods(
        [FromQuery] int? departmentId, [FromQuery] string? status,
        [FromQuery] DateOnly? startDate, [FromQuery] DateOnly? endDate)
    {
        return Ok(await periods.GetPeriodsAsync(departmentId, status, startDate, endDate));
    }

    [RequiresPeriodManagement]
    [HttpGet("{id:int}")]
    public async Task<IActionResult> GetPeriod(int id)
    {
        var period = await periods.GetPeriodAsync(id);
        return period == null ? NotFound(new { message = "Overtime period not found." }) : Ok(period);
    }

    [RequiresPeriodManagement]
    [HttpPost]
    public async Task<IActionResult> CreatePeriod(SaveOvertimePeriodDto request)
    {
        var id = await periods.SavePeriodAsync(null, CurrentUserId, request);
        if (id is not int periodId) throw new InvalidOperationException("Overtime period was not created.");
        //returns an HTTP 201 Created response
        return CreatedAtAction(nameof(GetPeriod), new { id = periodId }, await periods.GetPeriodAsync(periodId));
    }

    [RequiresPeriodManagement]
    [HttpPut("{id:int}")]
    public async Task<IActionResult> UpdatePeriod(int id, SaveOvertimePeriodDto request)
    {
        var updatedId = await periods.SavePeriodAsync(id, CurrentUserId, request);
        return updatedId == null ? NotFound(new { message = "Overtime period not found." }) : Ok(await periods.GetPeriodAsync(id));
    }

    [Authorize(Policy = "Manager")]
    [HttpGet("my-department")]
    public async Task<IActionResult> GetMyDepartment([FromQuery] string? status)
    {
        var departmentId = await periods.GetDepartmentIdAsync(CurrentUserId);
        return Ok(await periods.GetPeriodsAsync(departmentId, status));
    }

    [Authorize(Policy = "Manager")]
    [HttpPut("my-department/{id:int}/interval")]
    public async Task<IActionResult> UpdateInterval(int id, UpdatePeriodIntervalDto dates)
    {
        var updated = await periods.UpdateIntervalAsync(id, CurrentUserId, dates);
        return updated == null ? NotFound(new { message = "Overtime period not found." }) : Ok(updated);
    }

    [Authorize(Policy = "Manager")]
    [HttpGet("my-department/current")]
    public async Task<IActionResult> GetCurrentDepartmentPeriod()
    {
        var departmentId = await periods.GetDepartmentIdAsync(CurrentUserId);
        var period = (await periods.GetPeriodsAsync(departmentId, "Current")).SingleOrDefault();
        return period == null ? NoContent() : Ok(period);
    }

    [Authorize(Policy = "Manager")]
    [HttpGet("my-department/{id:int}")]
    public async Task<IActionResult> GetMyDepartmentPeriod(int id)
    {
        var departmentId = await periods.GetDepartmentIdAsync(CurrentUserId);
        var period = await periods.GetPeriodAsync(id, departmentId);
        return period == null ? NotFound(new { message = "Overtime period not found." }) : Ok(period);
    }
}
