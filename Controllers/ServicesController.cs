using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PerformanceApi.Data;

namespace PerformanceApi.Controllers;

[ApiController]
[Route("api/services")]
[Authorize]
public class ServicesController : ControllerBase
{
    private readonly AppDbContext _db;

    public ServicesController(AppDbContext db)
    {
        _db = db;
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

        var excludedServices = await _db.ServicesPermissions
            .Where(p => p.EmployeeCode == user.EmployeeCode && !p.IsAllowed)  // ببحث عن السجلات الخاصة ب اليوزر
            .Select(p => p.Service)
            .ToListAsync();

        bool isManager = await _db.Users.AnyAsync(u =>
            u.ManagerCode == user.EmployeeCode && u.IsActive);

        bool isProjectManager = await _db.Users.AnyAsync(u =>
            u.ProjectManagerCode == user.EmployeeCode && u.IsActive);

        var services = new List<object>();

        bool canSubmitPerformance = !excludedServices.Contains("Performance");

        if (canSubmitPerformance || isManager)
        {
            services.Add(new
            {
                name = "Performance",
                canSubmit = canSubmitPerformance,
                canApprove = isManager
            });
        }

        bool canSubmitTimesheet = !excludedServices.Contains("Timesheet");

        if (canSubmitTimesheet || isManager || isProjectManager)
        {
            services.Add(new
            {
                name = "Timesheet",
                canSubmit = canSubmitTimesheet,
                canApprove = isManager
            });
        }
        bool canSubmitOvertime = !excludedServices.Contains("Overtime");

if (canSubmitOvertime || isManager || isProjectManager)
{
    services.Add(new
    {
        name = "Overtime",
        canSubmit = canSubmitOvertime,
        canApprove = isManager
    });
}


        return Ok(services);
    }
}