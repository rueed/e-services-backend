using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using PerformanceApi.Data;
using PerformanceApi.Models;

namespace PerformanceApi.Services;

public sealed class AccountRoles(AppDbContext db)
{
    public const string SuperAdmin = "SuperAdmin";
    public const string Admin = "Admin";
    public const string ServicesAdmin = "ServicesAdmin";
    public const string ServiceManagementRoles = Admin + "," + ServicesAdmin;
    public const string Employee = "Employee";

    public IQueryable<UsersRole> Administrators =>
        db.UsersRoles.Where(link => link.Role!.RoleName == SuperAdmin ||
            link.Role.RoleName == Admin || link.Role.RoleName == ServicesAdmin);

    public Task<string?> GetActiveRoleAsync(int userId, CancellationToken cancellationToken = default) =>
        db.Users.Where(user => user.Id == userId && user.IsActive)
            .Select(user => db.UsersRoles.Any(link => link.EmployeeCode == user.EmployeeCode && link.Role!.RoleName == SuperAdmin)
                ? SuperAdmin
                : db.UsersRoles.Any(link => link.EmployeeCode == user.EmployeeCode && link.Role!.RoleName == Admin)
                    ? Admin
                    : db.UsersRoles.Any(link => link.EmployeeCode == user.EmployeeCode && link.Role!.RoleName == ServicesAdmin)
                        ? ServicesAdmin
                        : Employee)
            .SingleOrDefaultAsync(cancellationToken);

    public async Task ValidateSessionAsync(TokenValidatedContext context)
    {
        if (context.Principal?.Identity is not ClaimsIdentity identity ||
            !int.TryParse(identity.FindFirst("userId")?.Value, out var userId))
        {
            context.Fail("Invalid account identity.");
            return;
        }

        var role = await GetActiveRoleAsync(userId, context.HttpContext.RequestAborted);
        if (role is null || !string.Equals(identity.FindFirst("role")?.Value, role, StringComparison.Ordinal))
        {
            context.Fail("The account or its role has changed. Sign in again.");
            return;
        }

        // Existing Admin-only endpoints also authorize SuperAdmin.
        if (role == SuperAdmin)
            identity.AddClaim(new Claim(identity.RoleClaimType, Admin));
    }
}
