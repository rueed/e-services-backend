using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using PerformanceApi.Data;
using PerformanceApi.Dtos;
using PerformanceApi.Models;
using PerformanceApi.Services;

namespace PerformanceApi.Controllers;

[ApiController]
[Route("api/users")]
[Authorize]
public class UsersController : ControllerBase
{
    private readonly AuditLogService _audit;
    private readonly AppDbContext _db;
    private int? _createdId;
    private (int Id, string Reason)? _revocation;
    private readonly ActivityLogService _activity;
    private readonly AccountRoles _roles;

    public UsersController(AppDbContext db, AccountRoles roles, ActivityLogService activity, AuditLogService audit)
    {
        _audit = audit;
        _db = db;
        _roles = roles;
        _activity = activity;
    }

    private int CurrentUserId =>
        int.Parse(User.FindFirst("userId")!.Value);

    // Get all users - Admin only
    [HttpGet]
    [Authorize(Roles = AccountRoles.Admin)]
    public async Task<ActionResult<List<UserDirectoryDto>>> GetAll(CancellationToken cancellationToken)
    {
        var employees = await (
            from user in _db.Users
            where !user.IsDeleted
            join manager in _db.Users on user.ManagerCode equals manager.EmployeeCode into managers
            from manager in managers.DefaultIfEmpty()
            orderby user.Id
            select new UserDirectoryDto
            {
                Id = user.Id,
                EmployeeCode = user.EmployeeCode,
                FullName = user.FullName,
                DisplayName = user.DisplayName,
                Email = user.Email,
                Position = user.Position,
                DepartmentId = user.DepartmentId,
                DepartmentName = user.Department!.Name,
                ManagerCode = manager == null ? user.ManagerCode : manager.EmployeeCode,
                ManagerName = manager == null ? user.ManagerName : manager.FullName,
                ManagerEmail = user.ManagerEmail,
                IsActive = user.IsActive,
                IsManager = user.IsActive && _db.Users.Any(report =>
                    report.ManagerCode == user.EmployeeCode && report.IsActive && !report.IsDeleted),
                Role = _roles.Administrators.Any(link => link.EmployeeCode == user.EmployeeCode)
                    ? AccountRoles.Admin : null
            }).ToListAsync(cancellationToken);

        return Ok(employees);
    }

    // Get employees assigned to the current user
    [HttpGet("my-team")]
    public async Task<IActionResult> MyTeam()
    {
        var currentUser = await _db.Users.FindAsync(CurrentUserId);

        if (currentUser == null || !currentUser.IsActive || currentUser.IsDeleted)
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

        if (user == null || user.IsDeleted)
        {
            return NotFound();
        }

        var currentUser = await _db.Users.FindAsync(CurrentUserId);

        if (currentUser == null || !currentUser.IsActive || currentUser.IsDeleted)
        {
            return Unauthorized();
        }

        bool allowed =
            User.IsInRole(AccountRoles.Admin) ||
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
    [Authorize(Roles = AccountRoles.Admin)]
    public Task<IActionResult> Create(CreateUserDto dto, CancellationToken cancellationToken) =>
        MutateAccountAsync(() => CreateAsync(dto, cancellationToken), cancellationToken);

    private async Task<IActionResult> CreateAsync(CreateUserDto dto, CancellationToken cancellationToken)
    {
        if (dto.Role is not (null or AccountRoles.Admin))
            return InvalidRole();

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

            if (manager == null || !manager.IsActive || manager.IsDeleted)
            {
                return BadRequest("Invalid manager");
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

            IsActive = true,
            PasswordHash = null
        };

        _db.Users.Add(user);
        if (dto.Role == AccountRoles.Admin)
            AddAdminAssignment(user);

        await _db.SaveChangesAsync(cancellationToken);

        _createdId = user.Id;
        return CreatedAtAction(
            nameof(GetById),
            new { id = user.Id },
            await ToDtoAsync(user));
    }

    // Update employee - Admin only
    [HttpPut("{id:int}")]
    [Authorize(Roles = AccountRoles.Admin)]
    public Task<IActionResult> Update(int id, UpdateUserDto dto, CancellationToken cancellationToken) =>
        MutateAccountAsync(() => UpdateAsync(id, dto, cancellationToken), cancellationToken, id, true);

    private async Task<IActionResult> UpdateAsync(int id, UpdateUserDto dto, CancellationToken cancellationToken)
    {
        var user = await _db.Users.FindAsync(id);

        if (user == null || user.IsDeleted)
        {
            return NotFound();
        }

        if (dto.Role is not (null or AccountRoles.Admin))
            return InvalidRole();

        var isActive = dto.IsActive ?? user.IsActive;
        var statusChanged = user.IsActive != isActive;
        if ((!isActive || (dto.HasRoleChange && dto.Role == null)) &&
            await WouldLoseLastAdminAsync(user, cancellationToken))
            return LastAdminConflict();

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

            if (manager == null || ((!manager.IsActive || manager.IsDeleted) &&
                manager.EmployeeCode != user.ManagerCode))
            {
                return BadRequest("Invalid manager");
            }

            var visited = new HashSet<int>();
            User? ancestor = manager;

            while (ancestor != null)
            {
                if (ancestor.Id == user.Id || !visited.Add(ancestor.Id))
                    return BadRequest("Circular manager relationship");

                var ancestorManagerCode = ancestor.ManagerCode;
                ancestor = ancestorManagerCode == null ? null : await _db.Users.FirstOrDefaultAsync(
                    u => u.EmployeeCode == ancestorManagerCode, cancellationToken);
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

        user.IsActive = isActive;

        var directReports = await _db.Users
            .Where(u => u.ManagerCode == user.EmployeeCode && !u.IsDeleted)
            .ToListAsync();

        foreach (var employee in directReports)
        {
            employee.ManagerName = user.FullName;
            employee.ManagerEmail = user.Email;
        }

        var roleChanged = dto.HasRoleChange &&
            await SetAdminAssignmentAsync(user, dto.Role == AccountRoles.Admin, cancellationToken);
        await _db.SaveChangesAsync(cancellationToken);

        if (statusChanged || roleChanged)
            await RevokeSessionsAsync(user.Id, statusChanged ? (isActive ? "Account activated" : "Account deactivated") : "Role changed", cancellationToken);

        return Ok(await ToDtoAsync(user));
    }

    [HttpPut("{id:int}/status")]
    [Authorize(Roles = AccountRoles.Admin)]
    public Task<IActionResult> ChangeStatus(int id, UpdateUserStatusDto dto, CancellationToken cancellationToken) =>
        MutateAccountAsync(async () =>
        {
            var user = await _db.Users.FindAsync([id], cancellationToken);
            if (user == null || user.IsDeleted)
                return NotFound();

            var isActive = dto.IsActive!.Value;
            if (user.IsActive == isActive)
                return NoContent();

            if (!isActive && await WouldLoseLastAdminAsync(user, cancellationToken))
                return LastAdminConflict();

            user.IsActive = isActive;
            await _db.SaveChangesAsync(cancellationToken);
            await RevokeSessionsAsync(id, isActive ? "Account activated" : "Account deactivated", cancellationToken);
            return NoContent();
        }, cancellationToken, id);

    [HttpDelete("{id:int}")]
    [Authorize(Roles = AccountRoles.Admin)]
    public Task<IActionResult> Delete(int id, CancellationToken cancellationToken) =>
        MutateAccountAsync(async () =>
        {
            var user = await _db.Users.FindAsync([id], cancellationToken);
            if (user == null)
                return NotFound();

            if (user.IsDeleted)
                return NoContent();

            if (await WouldLoseLastAdminAsync(user, cancellationToken))
                return LastAdminConflict();

            user.IsDeleted = true;
            user.IsActive = false;
            user.DeletedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync(cancellationToken);
            await RevokeSessionsAsync(id, "Soft deletion", cancellationToken);
            return NoContent();
        }, cancellationToken, id);

    [HttpPut("{id:int}/role", Name = "Assign Role")]
    [Authorize(Roles = AccountRoles.Admin)]
    public Task<IActionResult> AssignRole(int id, CancellationToken cancellationToken) =>
        ChangeRoleAsync(id, assign: true, cancellationToken);

    [HttpDelete("{id:int}/role", Name = "Remove Role")]
    [Authorize(Roles = AccountRoles.Admin)]
    public Task<IActionResult> RemoveRole(int id, CancellationToken cancellationToken) =>
        ChangeRoleAsync(id, assign: false, cancellationToken);

    private Task<IActionResult> ChangeRoleAsync(int id, bool assign, CancellationToken cancellationToken) =>
        MutateAccountAsync(async () =>
        {
            var user = await _db.Users.FindAsync([id], cancellationToken);
            if (user == null || user.IsDeleted)
                return NotFound();

            if (!assign && await WouldLoseLastAdminAsync(user, cancellationToken))
                return LastAdminConflict();

            if (await SetAdminAssignmentAsync(user, assign, cancellationToken))
            {
                await _db.SaveChangesAsync(cancellationToken);
                await RevokeSessionsAsync(id, "Role changed", cancellationToken);
            }

            return NoContent();
        }, cancellationToken, id);

    private async Task<bool> SetAdminAssignmentAsync(
        User user, bool assign, CancellationToken cancellationToken)
    {
        var assignment = await _db.UsersRoles.FindAsync(
            [user.EmployeeCode, AccountRoles.AdminRoleId], cancellationToken);
        if (assign == (assignment != null))
            return false;

        if (assign)
            AddAdminAssignment(user);
        else
            _db.UsersRoles.Remove(assignment!);

        return true;
    }

    private void AddAdminAssignment(User user) =>
        _db.UsersRoles.Add(new UsersRole
        {
            User = user,
            EmployeeCode = user.EmployeeCode,
            RoleId = AccountRoles.AdminRoleId
        });

    private IActionResult InvalidRole() =>
        BadRequest(new { message = "Role must be Admin or null." });

    private async Task<bool> WouldLoseLastAdminAsync(User user, CancellationToken cancellationToken)
    {
        if (!user.IsActive || user.IsDeleted || string.IsNullOrWhiteSpace(user.PasswordHash) ||
            !await _roles.IsAdminAsync(user.EmployeeCode, cancellationToken))
            return false;

        return !await _roles.Administrators.AnyAsync(link =>
            link.EmployeeCode != user.EmployeeCode && link.User!.IsActive && !link.User.IsDeleted &&
            link.User.PasswordHash != null && link.User.PasswordHash.Trim() != "", cancellationToken);
    }

    private IActionResult LastAdminConflict() =>
        Conflict(new { message = "The last active Admin with a password cannot lose administrative access." });

    private async Task RevokeSessionsAsync(int id, string reason, CancellationToken cancellationToken)
    {
        _revocation = (id, reason);
        await _db.Users.Where(user => user.Id == id).ExecuteUpdateAsync(setters =>
            setters.SetProperty(user => user.TokenVersion, user => user.TokenVersion + 1), cancellationToken);
    }

    private async Task<IActionResult> MutateAccountAsync(
        Func<Task<IActionResult>> mutation, CancellationToken cancellationToken, int? id = null, bool reports = false)
    {
        await using var transaction = await _db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            await _db.Database.ExecuteSqlRawAsync("""
                DECLARE @result int;
                EXEC @result = sys.sp_getapplock
                    @Resource = N'PerformanceHub.AdministratorManagement',
                    @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 5000;
                IF @result < 0 THROW 51001, 'Administrator management lock unavailable.', 1;
                """, cancellationToken);
        }
        catch (Microsoft.Data.SqlClient.SqlException exception) when (exception.Number == 51001)
        {
            return Conflict(new { message = "Another administrator change is in progress. Try again." });
        }

        var actorId = CurrentUserId;
        if (!int.TryParse(User.FindFirstValue(TokenService.TokenVersionClaim), out var tokenVersion) ||
            !await _roles.Administrators.AnyAsync(link => link.User!.Id == actorId &&
                link.User.IsActive && !link.User.IsDeleted && link.User.TokenVersion == tokenVersion, cancellationToken))
            return Forbid();

        await _audit.IdentifyAsync(User, cancellationToken);
        var before = id.HasValue ? await _audit.EmployeesAsync(id.Value, reports, cancellationToken) : [];
        var result = await mutation();
        if (result is not (OkObjectResult or NoContentResult or CreatedAtActionResult))
            return result;

        var target = id ?? _createdId ?? throw new InvalidOperationException("Missing employee ID.");
        var after = await _audit.EmployeesAsync(target, reports, cancellationToken);
        foreach (var employee in after.Values)
            _audit.EmployeeChanges(before.GetValueOrDefault(employee.Id), employee);
        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        if (_revocation is { } change)
            await _activity.RevokeAsync(change.Id, change.Reason);
        return result;
    }

    // Convert User to UserDto
    private async Task<UserDto> ToDtoAsync(User user)
    {
        var role = await _roles.IsAdminAsync(user.EmployeeCode) ? AccountRoles.Admin : null;

        bool isManager = user.IsActive &&
            await _db.Users.AnyAsync(u =>
                u.ManagerCode == user.EmployeeCode &&
                u.IsActive);

        bool isProjectManager = user.IsActive && await _db.Users.AnyAsync(u =>
            u.ProjectManagerCode == user.EmployeeCode && u.IsActive);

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

            Role = role
        };
    }
}
