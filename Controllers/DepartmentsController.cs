using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PerformanceApi.Data;
using PerformanceApi.Models;

using PerformanceApi.Services;

namespace PerformanceApi.Controllers;

[ApiController]
[Route("api/departments")]
[Authorize]
public class DepartmentsController : ControllerBase
{
    private const int MaxNameLength = 100;
    private const string NameCollation = "Latin1_General_100_CI_AS";
    private readonly AuditLogService _audit;
    private readonly AppDbContext _db;

    public DepartmentsController(AppDbContext db, AuditLogService audit)
    {
        _audit = audit;
        _db = db;
    }

    // 1. Get all departments
    [HttpGet]
    public async Task<IActionResult> GetAll()
    {
        var departments = await _db.Departments.ToListAsync();

        return Ok(departments);
    }

    // 2. Admin: Create a department
    [HttpPost]
    [Authorize(Roles = AccountRoles.Admin)]
    public async Task<IActionResult> Create(Department request)
    {
        var name = request.Name?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > MaxNameLength)
            return BadRequest($"Department name must be between 1 and {MaxNameLength} characters.");

        await using var transaction = await _db.Database.BeginTransactionAsync();
        await LockDepartmentNamesAsync();
        await _audit.IdentifyAsync(User, HttpContext.RequestAborted);
        if (await _db.Departments.AnyAsync(d => EF.Functions.Collate(d.Name, NameCollation) == name))
            return BadRequest("Department already exists");

        string? previous = null;
        var department = new Department { Name = name };
        _db.Departments.Add(department);
        await _db.SaveChangesAsync();
        await _audit.DepartmentAsync(department.Id, previous, HttpContext.RequestAborted);
        await transaction.CommitAsync();

        return CreatedAtAction(
            nameof(GetAll),
            new { },
            department);
    }

    // 3. HR: Update a department
    [HttpPut("{id:int}")]
    [Authorize(Roles = AccountRoles.Admin)]
    public async Task<IActionResult> Update(int id, Department updated)
    {
        await using var transaction = await _db.Database.BeginTransactionAsync();
        await LockDepartmentNamesAsync();
        await _audit.IdentifyAsync(User, HttpContext.RequestAborted);
        var department = await _db.Departments.FindAsync(id);

        if (department == null)
            return NotFound();

        var name = updated.Name?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > MaxNameLength)
            return BadRequest($"Department name must be between 1 and {MaxNameLength} characters.");

        if (await _db.Departments.AnyAsync(d =>
            d.Id != id && EF.Functions.Collate(d.Name, NameCollation) == name))
        {
            return BadRequest("Department already exists");
        }

        var previous = department.Name;
        department.Name = name;

        await _db.SaveChangesAsync();
        await _audit.DepartmentAsync(department.Id, previous, HttpContext.RequestAborted);
        await transaction.CommitAsync();

        return Ok(department);
    }

    // Serialize creates and renames so they cannot both claim the same name.
    private Task LockDepartmentNamesAsync() => _db.Database.ExecuteSqlRawAsync(
        "DECLARE @result int; EXEC @result = sys.sp_getapplock " +
        "@Resource = N'PerformanceHub.DepartmentNames', @LockMode = 'Exclusive', " +
        "@LockOwner = 'Transaction', @LockTimeout = 5000; " +
        "IF @result < 0 THROW 51003, 'Department name lock unavailable.', 1;");
}
