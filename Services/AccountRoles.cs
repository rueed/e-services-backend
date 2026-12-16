using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using PerformanceApi.Data;
using PerformanceApi.Models;

namespace PerformanceApi.Services;

public sealed class AccountRoles(AppDbContext db)
{
    public const string Admin = "Admin";
    public const int AdminRoleId = 1;
    public const string RoleNameCollation = "Latin1_General_100_CI_AS";

    public IQueryable<UsersRole> Administrators =>
        db.UsersRoles.Where(link => link.RoleId == AdminRoleId);

    public Task<bool> IsAdminAsync(string employeeCode, CancellationToken cancellationToken = default) =>
        Administrators.AnyAsync(link => link.EmployeeCode == employeeCode, cancellationToken);

    public async Task<bool> CanSubmitAsync(string employeeCode, string service, CancellationToken cancellationToken = default)
    {
        return !await db.ServicesPermissions.AnyAsync(permission =>
            permission.EmployeeCode == employeeCode && permission.Service == service &&
            !permission.IsAllowed, cancellationToken);
    }

    public async Task ValidateSessionAsync(TokenValidatedContext context)
    {
        var principal = context.Principal;
        if (principal == null || ActivityLogService.SessionId(principal) is not Guid sessionId ||
            !int.TryParse(principal.FindFirstValue("userId"), out var userId) ||
            !int.TryParse(principal.FindFirstValue(TokenService.TokenVersionClaim), out var tokenVersion))
        {
            context.Fail("Invalid account identity or token version.");
            return;
        }

        var account = await db.Users.Where(user =>
                user.Id == userId && user.IsActive && !user.IsDeleted && user.TokenVersion == tokenVersion &&
                !db.RevokedSessions.Any(session => session.SessionId == sessionId))
            .Select(user => new
            {
                IsAdmin = Administrators.Any(link => link.EmployeeCode == user.EmployeeCode)
            })
            .SingleOrDefaultAsync(context.HttpContext.RequestAborted);

        var expectedRole = account?.IsAdmin == true ? Admin : null;
        var roles = principal.FindAll("role").Select(claim => claim.Value).ToArray();
        if (account == null || !roles.SequenceEqual(expectedRole == null ? [] : new[] { expectedRole }))
            context.Fail("The account or session has changed. Sign in again.");
    }
}
