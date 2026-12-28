using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PerformanceApi.Authorization;
using PerformanceApi.Data;
using PerformanceApi.Dtos;
using PerformanceApi.Services;

namespace PerformanceApi.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize(Roles = AccountRoles.Admin)]
public class HrController : ControllerBase
{
    private readonly AppDbContext _context;
    private readonly AccountRoles _roles;

    public HrController(AppDbContext context, AccountRoles roles)
    {
        _context = context;
        _roles = roles;
    }

    // Employee codes of everyone who has the Admin role
    private async Task<List<string>> GetAdminCodesAsync()
    {
        return await _roles.Administrators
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
    [Authorize(Policy = ServiceEnabledRequirement.PerformancePolicy)]
    public async Task<IActionResult> GetAllObjectives()
    {
        var adminCodes = await GetAdminCodesAsync();

        var list = await _context.Objectives
            .Where(o => o.User!.IsActive && !adminCodes.Contains(o.EmployeeCode))
            .InCurrentSets(_context)
            .OrderByDescending(o => o.CreatedAt)
            .Select(ObjectiveDto.Projection)
            .ToListAsync();

        return Ok(list);
    }
}
