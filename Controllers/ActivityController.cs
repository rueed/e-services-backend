using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PerformanceApi.Data;
using PerformanceApi.Services;

namespace PerformanceApi.Controllers;

[ApiController, Authorize, Route("api/activity")]
public sealed class ActivityController(AppDbContext db, AccountRoles roles, ActivityLogService activity) : ControllerBase
{
    public record OpenRequest([Required, StringLength(100)] string ServiceName);

    [HttpPost("service-opened")]
    public async Task<IActionResult> Open(OpenRequest request, CancellationToken ct)
    {
        if (!int.TryParse(User.FindFirst("userId")?.Value, out var id)) return Unauthorized();
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == id && u.IsActive && !u.IsDeleted, ct);
        if (user == null) return Unauthorized();

        var requested = request.ServiceName.Trim();
        var service = await db.ConfiguredServices.AsNoTracking().SingleOrDefaultAsync(s => s.Name == requested, ct);
        var name = service?.Name;
        bool allowed = false;
        if (service?.IsEnabled == true)
        {
            var builtIn = new[] { "Performance", "Timesheet" }
                .FirstOrDefault(n => n.Equals(name, StringComparison.OrdinalIgnoreCase));
            allowed = builtIn != null
                ? await roles.CanSubmitAsync(user.EmployeeCode, builtIn, ct) ||
                    await db.Users.AnyAsync(u => u.ManagerCode == user.EmployeeCode && u.IsActive, ct)
                : await db.ServicesPermissions.AnyAsync(p => p.EmployeeCode == user.EmployeeCode &&
                    p.IsAllowed && EF.Functions.Collate(p.Service, AccountRoles.RoleNameCollation) == name, ct);
        }

        // Never persist arbitrary text for an unknown service.
        await activity.ServiceAsync(user, ActivityLogService.SessionId(User), name, allowed);
        if (name == null) return NotFound();
        return allowed ? NoContent() : Forbid();
    }
}
