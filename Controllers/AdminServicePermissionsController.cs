using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PerformanceApi.Data;
using PerformanceApi.Dtos;
using PerformanceApi.Models;

namespace PerformanceApi.Controllers;

[ApiController]
[Route("api/admin/service-permissions")]
[Authorize(Roles = "Admin")]
public class AdminServicePermissionsController : ControllerBase
{
    private readonly AppDbContext _db;

    public AdminServicePermissionsController(AppDbContext db)
    {
        _db = db;
    }

    [HttpGet("{employeeCode}")]
    public async Task<IActionResult> GetPermissions(string employeeCode)
    {
        var user = await _db.Users
            .FirstOrDefaultAsync(u => u.EmployeeCode == employeeCode);

        if (user == null)
            return NotFound("Employee not found");

        var permissions = await _db.ServicesPermissions
            .Where(p => p.EmployeeCode == employeeCode)
            .ToListAsync();

        return Ok(new
        {
            employeeCode = user.EmployeeCode,
            performance = permissions
                .FirstOrDefault(p => p.Service == "Performance")?.IsAllowed ?? true,
            timesheet = permissions
                .FirstOrDefault(p => p.Service == "Timesheet")?.IsAllowed ?? true
        });
    }

    [HttpPut("{employeeCode}")]
    public async Task<IActionResult> UpdatePermission(
        string employeeCode,
        UpdateServicePermissionDto dto)
    {
        var user = await _db.Users
            .FirstOrDefaultAsync(u => u.EmployeeCode == employeeCode);

        if (user == null)
            return NotFound("Employee not found");

        var service = dto.Service.Trim();

        if (service != "Performance" && service != "Timesheet")
            return BadRequest("Invalid service");

        var permission = await _db.ServicesPermissions
            .FirstOrDefaultAsync(p =>
                p.EmployeeCode == employeeCode &&
                p.Service == service);

        if (permission == null)
        {
            permission = new ServicesPermission
            {
                EmployeeCode = employeeCode,
                Service = service,
                IsAllowed = dto.IsAllowed
            };

            _db.ServicesPermissions.Add(permission);
        }
        else
        {
            permission.IsAllowed = dto.IsAllowed;
        }

        await _db.SaveChangesAsync();

        return Ok(new
        {
            employeeCode,
            service,
            isAllowed = permission.IsAllowed
        });
    }
}