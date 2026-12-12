using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PerformanceApi.Data;

namespace PerformanceApi.Controllers;

// HR = an account with the Admin role. Read-only: HR can only look, not change.
[ApiController]
[Route("api/[controller]")]
[Authorize(Roles = "Admin")]
public class HrController : ControllerBase
{
    private readonly AppDbContext _context;

    public HrController(AppDbContext context)
    {
        _context = context;
    }

    // Employee codes of everyone who has the Admin role
    private async Task<List<string>> GetAdminCodesAsync()
    {
        return await _context.UsersRoles
            .Where(ur => ur.Role!.RoleName == "Admin" || ur.Role.RoleName == "SuperAdmin")
            .Select(ur => ur.EmployeeCode)
            .ToListAsync();
    }

    // GET api/hr/employees  -> every active employee (not Admin)
    [HttpGet("employees")]
    public async Task<IActionResult> GetEmployees()
    {
        var adminCodes = await GetAdminCodesAsync();

        var employees = await _context.Users
            .Where(u => u.IsActive && !adminCodes.Contains(u.EmployeeCode))
            .OrderBy(u => u.FullName)
            .Select(u => new
            {
                u.Id,
                u.FullName,
                u.Email,
                Department = _context.Departments
                    .Where(d => d.Id == u.DepartmentId)
                    .Select(d => d.Name)
                    .FirstOrDefault(),
                ManagerName = u.ManagerName
            })
            .ToListAsync();

        return Ok(employees);
    }

    // GET api/hr/objectives  -> the objectives of every active employee (not Admin)
    // (the frontend filters by user when HR clicks an employee)
    [HttpGet("objectives")]
    public async Task<IActionResult> GetAllObjectives()
    {
        var adminCodes = await GetAdminCodesAsync();

        var list = await _context.Objectives
            .Where(o => _context.Users.Any(u =>
                u.Id == o.UserId && u.IsActive && !adminCodes.Contains(u.EmployeeCode)))
            .OrderByDescending(o => o.CreatedAt)
            .ToListAsync();

        return Ok(list);
    }
}
