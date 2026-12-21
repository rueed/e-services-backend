using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PerformanceApi.Data;
using PerformanceApi.Services;

namespace PerformanceApi.Controllers;

[ApiController]
[Route("api/admin/services")]
[Authorize(Roles = AccountRoles.Admin)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AdminServicesController(AppDbContext db, ActivityLogService activity, AuditLogService audit) : ControllerBase
{
    public record AvailabilityRequest([Required, MaxLength(100)] string ServiceName, [Required] bool? IsEnabled);
    public record RestrictionRequest([Required, MaxLength(100)] string ServiceName, [Required] bool? Restricted);
    public record RenameRequest([Required, MaxLength(100)] string DisplayName);

    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct)
    {
        var services = await db.ConfiguredServices.OrderBy(s => s.Name)
            .Select(s => new { serviceId = s.Name, s.Name, s.IsEnabled, s.Restricted,
                s.DisplayName,
                selectedEmployeeCount = db.EligibleSelections.Count(p =>
                    EF.Functions.Collate(p.Service, AccountRoles.RoleNameCollation) == s.Name) }).ToListAsync(ct);
        return Ok(new { services });
    }

    [HttpPut("availability")]
    public async Task<IActionResult> Update(AvailabilityRequest request, CancellationToken ct)
    {
        var name = request.ServiceName.Trim();
        await using var transaction = await audit.BeginServiceAsync(User, ct);
        var service = await db.ConfiguredServices.SingleOrDefaultAsync(s => s.Name == name, ct);
        if (service == null) return NotFound(new { message = "Service not found." });

        service.IsEnabled = request.IsEnabled!.Value;
        await audit.SaveServiceAsync(service, ct);
        await transaction.CommitAsync(ct);
        var count = await db.EligibleSelections.CountAsync(p =>
            EF.Functions.Collate(p.Service, AccountRoles.RoleNameCollation) == service.Name, ct);
        return Ok(new { serviceId = service.Name, service.Name, service.DisplayName, service.IsEnabled, service.Restricted,
            selectedEmployeeCount = count });
    }

    [HttpPut("restriction")]
    public async Task<IActionResult> UpdateRestriction(RestrictionRequest request, CancellationToken ct)
    {
        var name = request.ServiceName.Trim();
        await using var transaction = await audit.BeginServiceAsync(User, ct);
        var service = await db.ConfiguredServices.SingleOrDefaultAsync(s => s.Name == name, ct);
        if (service == null) return NotFound(new { message = "Service not found." });
        var restricted = request.Restricted!.Value;
        if (service.Restricted != restricted)
        {
            if (!int.TryParse(User.FindFirst("userId")?.Value, out var administratorId)) return Unauthorized();
            var administrator = await db.Users.AsNoTracking()
                .SingleOrDefaultAsync(user => user.Id == administratorId && user.IsActive && !user.IsDeleted, ct);
            if (administrator == null) return Unauthorized();

            service.Restricted = restricted;
            await audit.SaveServiceAsync(service, ct);
            await transaction.CommitAsync(ct);
            await activity.ServicePermissionChangedAsync(administrator, ActivityLogService.SessionId(User), service.Name,
                restricted ? "Restriction enabled" : "Restriction disabled");
        }
        var count = await db.EligibleSelections.CountAsync(p =>
            EF.Functions.Collate(p.Service, AccountRoles.RoleNameCollation) == service.Name, ct);
        return Ok(new { serviceId = service.Name, service.Name, service.DisplayName, service.Restricted,
            selectedEmployeeCount = count });
    }

    [HttpPut("{serviceId}/name")]
    public async Task<IActionResult> Rename(string serviceId, RenameRequest request, CancellationToken ct)
    {
        var displayName = request.DisplayName.Trim();
        if (!IsValidName(displayName))
            return BadRequest(new { message = "Service names may contain letters, numbers, spaces, periods, ampersands, parentheses, underscores, and hyphens." });

        await using var transaction = await audit.BeginServiceAsync(User, ct);
        var service = await db.ConfiguredServices.SingleOrDefaultAsync(s => s.Name == serviceId, ct);
        if (service == null) return NotFound(new { message = "Service not found." });
        if (service.DisplayName == displayName)
            return Ok(new { serviceId = service.Name, service.Name, service.DisplayName,
                service.IsEnabled, service.Restricted });

        if (await db.ConfiguredServices.AnyAsync(s => s.Name != service.Name &&
                EF.Functions.Collate(s.DisplayName, "Latin1_General_100_CI_AS") == displayName, ct))
            return Conflict(new { message = "A service with this name already exists." });

        var administrator = await CurrentAdministratorAsync(ct);
        if (administrator == null) return Unauthorized();
        var previousName = service.DisplayName;
        service.DisplayName = displayName;
        try
        {
            await audit.SaveServiceAsync(service, ct);
            await transaction.CommitAsync(ct);
        }
        catch (DbUpdateException exception) when (exception.InnerException is Microsoft.Data.SqlClient.SqlException { Number: 2601 or 2627 })
        {
            return Conflict(new { message = "A service with this name already exists." });
        }
        await activity.ServiceManagementChangedAsync(administrator, ActivityLogService.SessionId(User), service.Name,
            "Renamed", $"{previousName} -> {displayName}");
        return Ok(new { serviceId = service.Name, service.Name, service.DisplayName,
            service.IsEnabled, service.Restricted });
    }

    [HttpDelete("{serviceId}")]
    public async Task<IActionResult> Delete(string serviceId, CancellationToken ct)
    {
        if (serviceId.Equals("Performance", StringComparison.OrdinalIgnoreCase) ||
            serviceId.Equals("Timesheet", StringComparison.OrdinalIgnoreCase))
            return Conflict(new { message = "Built-in services cannot be deleted." });

        await using var transaction = await audit.BeginServiceAsync(User, ct);
        var service = await db.ConfiguredServices.SingleOrDefaultAsync(s => s.Name == serviceId, ct);
        if (service == null) return NotFound(new { message = "Service not found." });
        var administrator = await CurrentAdministratorAsync(ct);
        if (administrator == null) return Unauthorized();

        service.IsDeleted = true;
        await audit.SaveServiceAsync(service, ct);
        await transaction.CommitAsync(ct);
        await activity.ServiceManagementChangedAsync(administrator, ActivityLogService.SessionId(User), service.Name,
            "Deleted", service.DisplayName);
        return NoContent();
    }

    private async Task<PerformanceApi.Models.User?> CurrentAdministratorAsync(CancellationToken ct)
    {
        if (!int.TryParse(User.FindFirst("userId")?.Value, out var id)) return null;
        return await db.Users.AsNoTracking().SingleOrDefaultAsync(user =>
            user.Id == id && user.IsActive && !user.IsDeleted, ct);
    }

    private static bool IsValidName(string name) => name.Length is > 0 and <= 100 &&
        name[0] != ' ' && name[^1] != ' ' && !name.Any(char.IsControl) &&
        name.All(character => char.IsLetterOrDigit(character) || character is ' ' or '.' or '&' or '(' or ')' or '_' or '-');
}
