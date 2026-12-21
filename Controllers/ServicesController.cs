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

    // Catalog services that have their own pages in the app. Each shows on the dashboard only while the
    // admin keeps it in the service catalog, enabled, and the user may access it (Service Management).
    private static readonly string[] BuiltInPages = ["Performance", "Timesheet", "Overtime"];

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

        var employeeCode = await _db.Users.Where(user => user.Id == userId && user.IsActive && !user.IsDeleted)
            .Select(user => user.EmployeeCode).SingleOrDefaultAsync(cancellationToken);
        if (employeeCode == null)
            return Unauthorized();

        var services = await _db.ConfiguredServices
            .Where(service => service.IsEnabled && !BuiltInPages.Contains(service.Name) &&
                (!service.Restricted || _db.ServicesPermissions.Any(permission => permission.EmployeeCode == employeeCode &&
                    permission.IsAllowed && EF.Functions.Collate(permission.Service, "Latin1_General_100_CI_AS") == service.Name)))
            .OrderBy(service => service.Name)
            .Select(service => new { serviceId = service.Name, service.Name, service.DisplayName, service.Restricted,
                isSelected = _db.ServicesPermissions.Any(permission => permission.EmployeeCode == employeeCode &&
                    permission.IsAllowed && EF.Functions.Collate(permission.Service, "Latin1_General_100_CI_AS") == service.Name),
                hasAccess = true, status = "Configured" })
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

        if (user == null || !user.IsActive || user.IsDeleted)
            return Unauthorized();

        bool isManager = await _db.Users.AnyAsync(u =>
            u.ManagerCode == user.EmployeeCode && u.IsActive);

        var services = new List<object>();

        var enabled = await _db.ConfiguredServices
            .Where(s => s.IsEnabled && BuiltInPages.Contains(s.Name))
            .Select(s => s.Name).ToListAsync(HttpContext.RequestAborted);

        foreach (var name in BuiltInPages)
        {
            if (!enabled.Contains(name, StringComparer.OrdinalIgnoreCase)) continue;

            bool isSelected = await _roles.IsSelectedAsync(user.EmployeeCode, name, HttpContext.RequestAborted);
            bool canAccess = await _roles.CanAccessServiceAsync(user.EmployeeCode, name, HttpContext.RequestAborted);
            if (canAccess)
                services.Add(await _db.ConfiguredServices.Where(s => s.Name == name)
                    .Select(s => (object)new { serviceId = name, name, displayName = s.DisplayName, restricted = s.Restricted,
                        isSelected, hasAccess = canAccess, canSubmit = canAccess, canApprove = isManager })
                    .SingleAsync(HttpContext.RequestAborted));
        }
        return Ok(services);
    }
}
