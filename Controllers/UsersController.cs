using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PerformanceApi.Data;
using PerformanceApi.Dtos;
using PerformanceApi.Models;

namespace PerformanceApi.Controllers;

[ApiController]
[Route("api/users")]
[Authorize]
public class UsersController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly PasswordHasher<User> _hasher = new();

    public UsersController(AppDbContext db)
    {
        _db = db;
    }

    private int CurrentUserId =>
        int.Parse(User.FindFirst("userId")!.Value);

    // Get all users - Admin only
    [HttpGet]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> GetAll()
    {
        var users = await _db.Users
            .OrderBy(u => u.Id)
            .ToListAsync();

        var result = new List<UserDto>();

        foreach (var user in users)
        {
            result.Add(await ToDtoAsync(user));
        }

        return Ok(result);
    }

    // Get employees assigned to the current user
    [HttpGet("my-team")]
    public async Task<IActionResult> MyTeam()
    {
        var currentUser = await _db.Users.FindAsync(CurrentUserId);

        if (currentUser == null || !currentUser.IsActive)
        {
            return Unauthorized();
        }

        var team = await _db.Users
            .Where(u =>
                u.ManagerCode == currentUser.EmployeeCode &&
                u.IsActive)
            .ToListAsync();

        if (team.Count == 0)
        {
            return Forbid();
        }

        var result = new List<UserDto>();

        foreach (var employee in team)
        {
            result.Add(await ToDtoAsync(employee));
        }

        return Ok(result);
    }

    // Get user by ID
    [HttpGet("{id:int}")]
    public async Task<IActionResult> GetById(int id)
    {
        var user = await _db.Users.FindAsync(id);

        if (user == null)
        {
            return NotFound();
        }

        var currentUser = await _db.Users.FindAsync(CurrentUserId);

        if (currentUser == null || !currentUser.IsActive)
        {
            return Unauthorized();
        }

        bool allowed =
            User.IsInRole("Admin") ||
            user.Id == currentUser.Id ||
            (user.ManagerCode == currentUser.EmployeeCode && user.IsActive);

        if (!allowed)
        {
            return Forbid();
        }

        return Ok(await ToDtoAsync(user));
    }

    // Create employee - Admin only
    [HttpPost]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Create(CreateUserDto dto)
    {
        var employeeCode = dto.EmployeeCode.Trim();
        var email = dto.Email.Trim();

        if (string.IsNullOrWhiteSpace(employeeCode))
        {
            return BadRequest("Employee code is required");
        }

        if (await _db.Users.AnyAsync(u => u.EmployeeCode == employeeCode))
        {
            return BadRequest("Employee code already exists");
        }

        if (await _db.Users.AnyAsync(u => u.Email == email))
        {
            return BadRequest("Email already exists");
        }

        if (!await _db.Departments.AnyAsync(d => d.Id == dto.DepartmentId))
        {
            return BadRequest("Department not found");
        }

        User? manager = null;

        if (!string.IsNullOrWhiteSpace(dto.ManagerCode))
        {
            var managerCode = dto.ManagerCode.Trim();

            if (managerCode == employeeCode)
            {
                return BadRequest("A user cannot manage himself");
            }

            manager = await _db.Users.FirstOrDefaultAsync(u =>
                u.EmployeeCode == managerCode);

            if (manager == null || !manager.IsActive)
            {
                return BadRequest("Invalid manager");
            }

            if (await IsAdminAsync(manager.EmployeeCode))
            {
                return BadRequest("Admin cannot be assigned as manager");
            }
        }

        var user = new User
        {
            EmployeeCode = employeeCode,
            FullName = dto.FullName.Trim(),
            DisplayName = dto.DisplayName.Trim(),
            Email = email,
            Position = dto.Position.Trim(),
            DepartmentId = dto.DepartmentId,

            ManagerCode = manager?.EmployeeCode,
            ManagerName = manager?.FullName,
            ManagerEmail = manager?.Email,

            IsActive = true
        };

        user.PasswordHash = _hasher.HashPassword(user, dto.Password);

        _db.Users.Add(user);
        await _db.SaveChangesAsync();

        return CreatedAtAction(
            nameof(GetById),
            new { id = user.Id },
            await ToDtoAsync(user));
    }

    // Update employee - Admin only
    [HttpPut("{id:int}")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Update(int id, UpdateUserDto dto)
    {
        var user = await _db.Users.FindAsync(id);

        if (user == null)
        {
            return NotFound();
        }

        if (await IsAdminAsync(user.EmployeeCode))
        {
            return BadRequest("Admin accounts cannot be modified here");
        }

        var email = dto.Email.Trim();

        if (await _db.Users.AnyAsync(u => u.Email == email && u.Id != id))
        {
            return BadRequest("Email already exists");
        }

        if (!await _db.Departments.AnyAsync(d => d.Id == dto.DepartmentId))
        {
            return BadRequest("Department not found");
        }

        User? manager = null;

        if (!string.IsNullOrWhiteSpace(dto.ManagerCode))
        {
            var managerCode = dto.ManagerCode.Trim();

            if (managerCode == user.EmployeeCode)
            {
                return BadRequest("A user cannot manage himself");
            }

            manager = await _db.Users.FirstOrDefaultAsync(u =>
                u.EmployeeCode == managerCode);

            if (manager == null || !manager.IsActive)
            {
                return BadRequest("Invalid manager");
            }

            if (await IsAdminAsync(manager.EmployeeCode))
            {
                return BadRequest("Admin cannot be assigned as manager");
            }

            var visited = new HashSet<string>();
            string? nextManagerCode = manager.EmployeeCode;

            while (nextManagerCode != null)
            {
                if (nextManagerCode == user.EmployeeCode)
                {
                    return BadRequest("Circular manager relationship");
                }

                if (!visited.Add(nextManagerCode))
                {
                    return BadRequest("Circular manager relationship");
                }

                var nextManager = await _db.Users.FirstOrDefaultAsync(u =>
                    u.EmployeeCode == nextManagerCode);

                nextManagerCode = nextManager?.ManagerCode;
            }
        }

        user.FullName = dto.FullName.Trim();
        user.DisplayName = dto.DisplayName.Trim();
        user.Email = email;
        user.Position = dto.Position.Trim();
        user.DepartmentId = dto.DepartmentId;

        user.ManagerCode = manager?.EmployeeCode;
        user.ManagerName = manager?.FullName;
        user.ManagerEmail = manager?.Email;

        user.IsActive = dto.IsActive;

        var directReports = await _db.Users
            .Where(u => u.ManagerCode == user.EmployeeCode)
            .ToListAsync();

        foreach (var employee in directReports)
        {
            employee.ManagerName = user.FullName;
            employee.ManagerEmail = user.Email;
        }

        await _db.SaveChangesAsync();

        return Ok(await ToDtoAsync(user));
    }

    // Deactivate employee - Admin only
    [HttpDelete("{id:int}")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Deactivate(int id)         // soft delete
    {
        var user = await _db.Users.FindAsync(id);

        if (user == null)
        {
            return NotFound();
        }

        if (await IsAdminAsync(user.EmployeeCode))
        {
            return BadRequest("Admin accounts cannot be deactivated here");
        }

        user.IsActive = false;

        await _db.SaveChangesAsync();

        return NoContent();
    }

    // Check Admin role from UsersRole table
    private async Task<bool> IsAdminAsync(string employeeCode)
    {
        return await _db.UsersRoles.AnyAsync(ur =>
            ur.EmployeeCode == employeeCode &&
            ur.Role!.RoleName == "Admin");
    }

    // Convert User to UserDto
    private async Task<UserDto> ToDtoAsync(User user)
    {
        bool isAdmin = await IsAdminAsync(user.EmployeeCode);

        bool isManager = user.IsActive && !isAdmin &&
            await _db.Users.AnyAsync(u =>
                u.ManagerCode == user.EmployeeCode &&
                u.IsActive);

        bool isProjectManager = user.IsActive && await _db.Users.AnyAsync(u =>
            u.Id != user.Id && u.ProjectManagerCode == user.EmployeeCode && u.IsActive);

        return new UserDto
        {
            Id = user.Id,
            EmployeeCode = user.EmployeeCode,
            FullName = user.FullName,
            DisplayName = user.DisplayName,
            Email = user.Email,
            Position = user.Position,

            DepartmentId = user.DepartmentId,

            ManagerCode = user.ManagerCode,
            ProjectManagerCode = user.ProjectManagerCode,
            ManagerName = user.ManagerName,
            ManagerEmail = user.ManagerEmail,

            IsActive = user.IsActive,
            IsManager = isManager,
            IsProjectManager = isProjectManager,

            Role = isAdmin ? "Admin" : "Employee"
        };
    }
}
