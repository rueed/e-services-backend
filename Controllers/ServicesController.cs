using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PerformanceApi.Data;
using PerformanceApi.Services;

namespace PerformanceApi.Controllers;

[ApiController]
[Route("api/services")]
[Authorize]
public class ServicesController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly AccountRoles _roles;

    public ServicesController(AppDbContext db, AccountRoles roles)
    {
        _db = db;
        _roles = roles;
    }

    [HttpGet("configured")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> GetMyConfiguredServices(CancellationToken cancellationToken)
    {
        if (!int.TryParse(User.FindFirst("userId")?.Value, out var userId))
            return Unauthorized();

        var employeeCode = await _db.Users.Where(user => user.Id == userId && user.IsActive)
            .Select(user => user.EmployeeCode).SingleOrDefaultAsync(cancellationToken);
        if (employeeCode == null)
            return Unauthorized();

        var services = await _db.ConfiguredServices
            .Where(service => service.IsEnabled && service.Name != "Performance" && service.Name != "Timesheet" &&
                _db.ServicesPermissions.Any(permission => permission.EmployeeCode == employeeCode &&
                    permission.IsAllowed &&
                    EF.Functions.Collate(permission.Service, "Latin1_General_100_CI_AS") == service.Name))
            .OrderBy(service => service.Name)
            .Select(service => new { service.Name, status = "Configured" })
            .ToListAsync(cancellationToken);

        return Ok(new { services });
    }

    [HttpGet]
    public async Task<IActionResult> GetMyServices()
    {
        var id = User.FindFirst("userId")?.Value;   // هاد بقرا اليوزر من ال jwt 

        if (!int.TryParse(id, out int userId))   //  احنا بنجيب ال userid من ال jwt string ف بنحوبه ل int
            return Unauthorized();

        var user = await _db.Users.FindAsync(userId);

        if (user == null || !user.IsActive)
            return Unauthorized();

        bool isManager = await _db.Users.AnyAsync(u =>
            u.ManagerCode == user.EmployeeCode && u.IsActive);

        bool isProjectManager = await _db.Users.AnyAsync(u =>
            u.ProjectManagerCode == user.EmployeeCode && u.IsActive);

        var services = new List<object>();

        var enabled = await _db.ConfiguredServices
            .Where(s => s.IsEnabled && (s.Name == "Performance" || s.Name == "Timesheet"))
            .Select(s => s.Name).ToListAsync(HttpContext.RequestAborted);

        foreach (var name in new[] { "Performance", "Timesheet" })
        {
            if (!enabled.Contains(name, StringComparer.OrdinalIgnoreCase)) continue;

            bool canSubmit = await _roles.CanSubmitAsync(user.EmployeeCode, name, HttpContext.RequestAborted);
            // project managers review Timesheets of their project members, so they see Timesheet too
            bool canSee = canSubmit || isManager || (name == "Timesheet" && isProjectManager);
            if (canSee)
                services.Add(new { name, canSubmit, canApprove = isManager });
        }
        // Overtime is not in the service catalog yet: everyone may use it unless an admin blocked them
        bool canSubmitOvertime = await _roles.CanSubmitAsync(user.EmployeeCode, "Overtime", HttpContext.RequestAborted);
        if (canSubmitOvertime || isManager || isProjectManager)
            services.Add(new { name = "Overtime", canSubmit = canSubmitOvertime, canApprove = isManager });

        return Ok(services);
    }
}
