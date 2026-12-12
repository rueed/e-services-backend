using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using PerformanceApi.Data;
using PerformanceApi.Dtos;
using PerformanceApi.Models;
using PerformanceApi.Services;

namespace PerformanceApi.Controllers;

[ApiController]
[Route("api/admin/administrators")]
[Authorize(Roles = AccountRoles.SuperAdmin)]
public sealed class AdministratorsController(
    AppDbContext db, AccountRoles roles, IConfiguration configuration) : ControllerBase
{
    private string? InitialEmployeeCode => configuration["Administration:InitialSuperAdminEmployeeCode"]?.Trim();

    [HttpGet]
    public async Task<IActionResult> List(CancellationToken cancellationToken)
    {
        var initialCode = InitialEmployeeCode;
        var assignments = roles.Administrators;
        return Ok(await db.Users
            .Where(user => assignments.Any(link => link.EmployeeCode == user.EmployeeCode))
            .OrderBy(user => user.FullName).ThenBy(user => user.Id)
            .Select(user => new AdministratorDto(user.Id, user.EmployeeCode, user.FullName, user.Email,
                user.DepartmentId,
                assignments.Any(link => link.EmployeeCode == user.EmployeeCode && link.Role!.RoleName == AccountRoles.SuperAdmin)
                    ? AccountRoles.SuperAdmin
                    : assignments.Any(link => link.EmployeeCode == user.EmployeeCode && link.Role!.RoleName == AccountRoles.Admin)
                        ? AccountRoles.Admin : AccountRoles.ServicesAdmin,
                user.IsActive, user.PasswordHash != null && user.PasswordHash != "",
                user.EmployeeCode == initialCode))
            .ToListAsync(cancellationToken));
    }

    [HttpPost]
    public Task<IActionResult> Create(CreateAdministratorDto dto, CancellationToken cancellationToken) =>
        MutateAsync(async _ =>
        {
            var code = dto.EmployeeCode.Trim();
            var email = dto.Email.Trim();
            if (await db.Users.AnyAsync(u => u.EmployeeCode == code || u.Email == email, cancellationToken))
                return Conflict(new { message = "The email or employee code is already in use." });

            if (!await db.Departments.AnyAsync(d => d.Id == dto.DepartmentId, cancellationToken))
                return BadRequest(new { message = "Department not found." });

            var role = await db.Roles.SingleOrDefaultAsync(r => r.RoleName == dto.Role, cancellationToken);
            if (role == null)
                return Conflict(new { message = "The selected role has not been provisioned." });
            var user = new User
            {
                EmployeeCode = code,
                FullName = dto.FullName.Trim(),
                DisplayName = dto.FullName.Trim(),
                Email = email,
                Position = "Administrator",
                DepartmentId = dto.DepartmentId,
                IsActive = true,
                PasswordHash = null
            };
            db.UsersRoles.Add(new UsersRole { User = user, EmployeeCode = code, RoleId = role.RoleId });
            await db.SaveChangesAsync(cancellationToken);
            return StatusCode(StatusCodes.Status201Created,
                new AdministratorDto(user.Id, code, user.FullName, email, user.DepartmentId, dto.Role, true, false, false));
        }, cancellationToken);

    [HttpPut("{id:int}/role")]
    public Task<IActionResult> ChangeRole(int id, AdministratorRoleDto dto, CancellationToken cancellationToken) =>
        MutateAsync(async initialId =>
        {
            var assignments = await GetAssignmentsAsync(id, cancellationToken);
            if (assignments.Count == 0)
                return NotFound(new { message = "Administrator not found." });

            var user = assignments[0].User!;
            var isSuperAdmin = assignments.Any(link => link.Role!.RoleName == AccountRoles.SuperAdmin);
            if (isSuperAdmin && dto.Role != AccountRoles.SuperAdmin &&
                (id == initialId || !await CanRemoveSuperAdminAsync(user, cancellationToken)))
                return ProtectedAccount();

            var desiredRole = await db.Roles.SingleOrDefaultAsync(r => r.RoleName == dto.Role, cancellationToken);
            if (desiredRole == null)
                return Conflict(new { message = "The selected role has not been provisioned." });
            db.UsersRoles.RemoveRange(assignments.Where(link => link.RoleId != desiredRole.RoleId));
            if (!assignments.Any(link => link.RoleId == desiredRole.RoleId))
                db.UsersRoles.Add(new UsersRole { EmployeeCode = user.EmployeeCode, RoleId = desiredRole.RoleId });

            await db.SaveChangesAsync(cancellationToken);
            return NoContent();
        }, cancellationToken);

    [HttpPut("{id:int}/status")]
    public Task<IActionResult> ChangeStatus(int id, AdministratorStatusDto dto, CancellationToken cancellationToken) =>
        MutateAsync(async initialId =>
        {
            var assignments = await GetAssignmentsAsync(id, cancellationToken);
            if (assignments.Count == 0)
                return NotFound(new { message = "Administrator not found." });

            var user = assignments[0].User!;
            if (dto.IsActive == false && (id == initialId ||
                (assignments.Any(link => link.Role!.RoleName == AccountRoles.SuperAdmin) &&
                 !await CanRemoveSuperAdminAsync(user, cancellationToken))))
                return ProtectedAccount();

            user.IsActive = dto.IsActive!.Value;
            await db.SaveChangesAsync(cancellationToken);
            return NoContent();
        }, cancellationToken);

    private Task<List<UsersRole>> GetAssignmentsAsync(int id, CancellationToken cancellationToken) =>
        roles.Administrators.Include(link => link.User).Include(link => link.Role)
            .Where(link => link.User!.Id == id).ToListAsync(cancellationToken);

    private async Task<bool> CanRemoveSuperAdminAsync(User user, CancellationToken cancellationToken) =>
        !user.IsActive || string.IsNullOrEmpty(user.PasswordHash) ||
        await roles.Administrators.AnyAsync(link => link.Role!.RoleName == AccountRoles.SuperAdmin &&
            link.User!.Id != user.Id && link.User.IsActive &&
            link.User.PasswordHash != null && link.User.PasswordHash != "", cancellationToken);

    private IActionResult ProtectedAccount() =>
        Conflict(new { message = "The initial or last active SuperAdmin cannot be demoted or deactivated." });

    private async Task<IActionResult> MutateAsync(Func<int, Task<IActionResult>> change, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        // Serialize account administration across API instances and recheck the actor inside the lock.
        await db.Database.ExecuteSqlRawAsync(
            "DECLARE @result int; EXEC @result = sys.sp_getapplock " +
            "@Resource = N'PerformanceHub.AdministratorManagement', @LockMode = 'Exclusive', " +
            "@LockOwner = 'Transaction', @LockTimeout = 5000; " +
            "IF @result < 0 THROW 51001, 'Administrator management lock unavailable.', 1;",
            cancellationToken);

        if (!int.TryParse(User.FindFirst("userId")?.Value, out var actorId) ||
            await roles.GetActiveRoleAsync(actorId, cancellationToken) != AccountRoles.SuperAdmin)
            return Forbid();

        var code = InitialEmployeeCode;
        var initialId = await roles.Administrators
            .Where(link => link.EmployeeCode == code && link.Role!.RoleName == AccountRoles.SuperAdmin &&
                link.User!.IsActive && link.User.PasswordHash != null && link.User.PasswordHash != "")
            .Select(link => (int?)link.User!.Id).SingleOrDefaultAsync(cancellationToken);
        if (initialId == null)
            return Conflict(new { message = "The initial SuperAdmin has not been configured." });

        try
        {
            var result = await change(initialId.Value);
            await transaction.CommitAsync(cancellationToken);
            return result;
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            return Conflict(new { message = "The email or employee code is already in use." });
        }
    }
}
