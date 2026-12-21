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
        return await CanAccessServiceAsync(employeeCode, service, cancellationToken);
    }

    public async Task<bool> CanAccessServiceAsync(string employeeCode, string service, CancellationToken cancellationToken = default)
    {
        var catalog = await db.ConfiguredServices.AsNoTracking()
            .Where(row => EF.Functions.Collate(row.Name, RoleNameCollation) == service && row.IsEnabled)
            .Select(row => new { row.Restricted })
            .SingleOrDefaultAsync(cancellationToken);
        if (catalog == null) return false;
        if (!catalog.Restricted) return true;
        return await db.ServicesPermissions.AnyAsync(permission =>
            permission.EmployeeCode == employeeCode && permission.IsAllowed &&
            EF.Functions.Collate(permission.Service, RoleNameCollation) == service, cancellationToken);
    }

    public async Task<bool> IsSelectedAsync(string employeeCode, string service, CancellationToken cancellationToken = default) =>
        await db.ServicesPermissions.AnyAsync(permission =>
            permission.EmployeeCode == employeeCode && permission.IsAllowed &&
            EF.Functions.Collate(permission.Service, RoleNameCollation) == service, cancellationToken);

    public async Task ValidateSessionAsync(TokenValidatedContext context)
    {
        var principal = context.Principal;
        var selectedSession = context.Request.Headers["X-Session-Id"].ToString();
        if (principal == null || ActivityLogService.SessionId(principal) is not Guid sessionId ||
            !Guid.TryParse(selectedSession, out var selectedSessionId) || selectedSessionId != sessionId ||
            !int.TryParse(principal.FindFirstValue("userId"), out var userId) ||
            !int.TryParse(principal.FindFirstValue(TokenService.TokenVersionClaim), out var tokenVersion) ||
            !long.TryParse(principal.FindFirstValue("exp"), out var expiresUnix) ||
            !Guid.TryParse(principal.FindFirstValue(TokenService.BrowserGroupClaim), out var browserGroupId) ||
            !BrowserSessionGroupService.TryHashCookie(
                context.Request.Cookies[AuthCookie.BrowserGroupName], out var browserSecretHash))
        {
            context.Fail("Invalid session selector, account identity, or browser group.");
            return;
        }

        var now = DateTime.UtcNow;
        var tokenExpiresAt = DateTimeOffset.FromUnixTimeSeconds(expiresUnix).UtcDateTime;
        var associated = await db.BrowserGroupSessions.AsNoTracking().AnyAsync(session =>
            session.SessionId == sessionId && session.UserId == userId && session.BrowserGroupId == browserGroupId &&
            session.ExpiresAt == tokenExpiresAt && session.ExpiresAt > now &&
            db.BrowserSessionGroups.Any(group => group.Id == browserGroupId &&
                group.SecretHash == browserSecretHash && group.RevokedAt == null && group.ExpiresAt > now),
            context.HttpContext.RequestAborted);
        var account = await db.Users.Where(user =>
                associated && user.Id == userId && user.IsActive && !user.IsDeleted && user.TokenVersion == tokenVersion &&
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
