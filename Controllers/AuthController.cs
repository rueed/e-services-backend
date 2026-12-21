using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PerformanceApi.Data;
using PerformanceApi.Dtos;
using PerformanceApi.Models;
using PerformanceApi.Services;

namespace PerformanceApi.Controllers;

[ApiController]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("api/auth")]
public class AuthController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly TokenService _tokens;
    private readonly ActivityLogService _activity;
    private readonly AccountRoles _roles;
    private readonly BrowserSessionGroupService _browserGroups;
    private readonly PasswordHasher<User> _hasher = new();

    public AuthController(AppDbContext db, TokenService tokens, AccountRoles roles, ActivityLogService activity,
        BrowserSessionGroupService browserGroups)
    {
        _db = db;
        _tokens = tokens;
        _roles = roles;
        _activity = activity;
        _browserGroups = browserGroups;
    }

    [AllowAnonymous]
    [HttpPost("browser-session-group")]
    public async Task<IActionResult> EstablishBrowserGroup(CancellationToken cancellationToken)
    {
        var expiresAt = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.AddHours(8).ToUnixTimeSeconds()).UtcDateTime;
        await using var transaction = await _db.Database.BeginTransactionAsync(cancellationToken);
        var group = await _browserGroups.ResolveAsync(
            Request.Cookies[AuthCookie.BrowserGroupName], expiresAt, cancellationToken);
        // A second tab only needs the existing cookie. Do not renew a group
        // or write its expiry index before credentials have been verified.
        if (_db.Entry(group.Group).State == EntityState.Added)
            await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        Response.Cookies.Append(AuthCookie.BrowserGroupName, group.CookieValue,
            AuthCookie.Options(new DateTimeOffset(group.Group.ExpiresAt, TimeSpan.Zero)));
        return NoContent();
    }

    [AllowAnonymous]
    [HttpPost("login")]
    public async Task<ActionResult<LoginResponseDto>> Login(LoginRequestDto request, CancellationToken cancellationToken)
    {
        var submitted = DateTime.UtcNow;
        var user = await _db.Users
            .FirstOrDefaultAsync(u => u.Email == request.Email.Trim(), cancellationToken);

        await _activity.LoginAttemptAsync(user, request.Email.Trim(), submitted);
        if (user == null || !user.IsActive || user.IsDeleted || string.IsNullOrEmpty(user.PasswordHash) ||
            _hasher.VerifyHashedPassword(user, user.PasswordHash, request.Password) == PasswordVerificationResult.Failed)
        {
            await _activity.LoginFailedAsync(user, request.Email.Trim());
            return Unauthorized("Invalid email or password");
        }

        var role = await GetRoleAsync(user, cancellationToken);
        var dto = await ToDtoAsync(user, role, cancellationToken);

        var expiresAt = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.AddHours(8).ToUnixTimeSeconds()).UtcDateTime;
        await using var transaction = await _db.Database.BeginTransactionAsync(cancellationToken);
        var group = await _browserGroups.ResolveAsync(
            Request.Cookies[AuthCookie.BrowserGroupName], expiresAt, cancellationToken);
        // Renew only during authenticated session insertion, under the group lock.
        if (group.Group.ExpiresAt < expiresAt) group.Group.ExpiresAt = expiresAt;
        var issued = _tokens.CreateToken(user, role, group.Group.Id, expiresAt);
        _db.BrowserGroupSessions.Add(new BrowserGroupSession
        {
            SessionId = issued.SessionId,
            BrowserGroupId = group.Group.Id,
            UserId = user.Id,
            CreatedAt = DateTime.UtcNow,
            ExpiresAt = issued.ExpiresAt
        });
        ActivityLogService.StageLoginSuccess(_db, user, issued.SessionId, issued.ExpiresAt);
        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        Response.Cookies.Append(AuthCookie.BrowserGroupName, group.CookieValue,
            AuthCookie.Options(new DateTimeOffset(group.Group.ExpiresAt, TimeSpan.Zero)));
        Response.Cookies.Append(AuthCookie.SessionName(issued.SessionId), issued.Token,
            AuthCookie.Options(new DateTimeOffset(issued.ExpiresAt, TimeSpan.Zero)));
        return Ok(new LoginResponseDto
        {
            SessionId = issued.SessionId,
            User = dto
        });
    }

    [Authorize]
    [HttpPost("logout")]
    public async Task<IActionResult> Logout(CancellationToken cancellationToken)
    {
        if (CurrentSession() is not { } session ||
            !BrowserSessionGroupService.TryHashCookie(Request.Cookies[AuthCookie.BrowserGroupName], out var secretHash))
            return Unauthorized();

        await using var transaction = await _db.Database.BeginTransactionAsync(cancellationToken);
        await BrowserSessionGroupService.AcquireLockAsync(_db, session.BrowserGroupId, cancellationToken);
        var group = await _db.BrowserSessionGroups.SingleOrDefaultAsync(value =>
            value.Id == session.BrowserGroupId && value.SecretHash == secretHash &&
            value.RevokedAt == null && value.ExpiresAt > DateTime.UtcNow,
            cancellationToken);
        if (group == null) return Unauthorized();

        var members = await _db.BrowserGroupSessions.Where(value => value.BrowserGroupId == group.Id)
            .OrderBy(value => value.SessionId).ToListAsync(cancellationToken);
        if (!members.Any(value => value.SessionId == session.SessionId && value.UserId == session.UserId &&
                value.ExpiresAt > DateTime.UtcNow) ||
            await _db.RevokedSessions.AnyAsync(value => value.SessionId == session.SessionId, cancellationToken))
            return Unauthorized();

        var now = DateTime.UtcNow;
        var activeMembers = members.Where(value => value.ExpiresAt > now).ToArray();
        var alreadyRevoked = await _db.RevokedSessions.Where(value => activeMembers.Select(member => member.SessionId)
                .Contains(value.SessionId)).Select(value => value.SessionId).ToListAsync(cancellationToken);
        var sessionsToRevoke = activeMembers.Where(value => !alreadyRevoked.Contains(value.SessionId)).ToArray();
        var users = await _db.Users.Where(user => sessionsToRevoke.Select(value => value.UserId).Contains(user.Id))
            .ToDictionaryAsync(user => user.Id, cancellationToken);
        if (!users.TryGetValue(session.UserId, out var initiatingUser) || !initiatingUser.IsActive ||
            initiatingUser.IsDeleted || initiatingUser.TokenVersion != session.TokenVersion)
            return Unauthorized();

        var closedSessions = await _db.ActivityLogs.Where(log =>
                sessionsToRevoke.Select(value => value.SessionId).Contains(log.SessionId!.Value) &&
                (log.ActivityType == "Logout" || log.ActivityType == "Session Expired" ||
                 log.ActivityType == "Session Revoked"))
            .Select(log => log.SessionId!.Value).Distinct().ToListAsync(cancellationToken);
        if (closedSessions.Contains(session.SessionId)) return Unauthorized();

        _db.RevokedSessions.AddRange(sessionsToRevoke.Select(value => new RevokedSession
        {
            SessionId = value.SessionId,
            UserId = value.UserId,
            RevokedAt = now,
            ExpiresAt = value.ExpiresAt
        }));
        group.RevokedAt = now;

        var otherSessions = sessionsToRevoke.Where(value => value.SessionId != session.SessionId &&
                users.ContainsKey(value.UserId) && !closedSessions.Contains(value.SessionId))
            .Select(value => (value.SessionId, users[value.UserId]));
        ActivityLogService.StageBrowserWideLogout(_db, initiatingUser, session.SessionId, otherSessions);
        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        foreach (var member in members)
            Response.Cookies.Delete(AuthCookie.SessionName(member.SessionId), AuthCookie.Options());
        Response.Cookies.Delete(AuthCookie.BrowserGroupName, AuthCookie.Options());
        return NoContent();
    }

    private readonly record struct Session(int UserId, Guid SessionId, Guid BrowserGroupId,
        int TokenVersion, DateTime ExpiresAt);

    private Session? CurrentSession()
    {
        if (User.Identity?.IsAuthenticated != true ||
            !int.TryParse(User.FindFirst("userId")?.Value, out var userId) ||
            !int.TryParse(User.FindFirst(TokenService.TokenVersionClaim)?.Value, out var tokenVersion) ||
            !Guid.TryParse(User.FindFirst(TokenService.BrowserGroupClaim)?.Value, out var browserGroupId) ||
            ActivityLogService.SessionId(User) is not Guid sessionId ||
            !long.TryParse(User.FindFirst("exp")?.Value, out var expiration))
            return null;

        return new Session(userId, sessionId, browserGroupId, tokenVersion,
            DateTimeOffset.FromUnixTimeSeconds(expiration).UtcDateTime);
    }

    [Authorize]
    [HttpGet("me")]
    public async Task<ActionResult<UserDto>> Me()
    {
        var id = User.FindFirst("userId")?.Value;

        if (!int.TryParse(id, out int userId))
        {
            return Unauthorized();
        }

        var user = await _db.Users.FindAsync(userId);

        if (user == null || !user.IsActive || user.IsDeleted)
        {
            return Unauthorized();
        }

        Response.Headers["X-Session-Id"] = ActivityLogService.SessionId(User).ToString();
        return Ok(await ToDtoAsync(user, await GetRoleAsync(user)));
    }

    private async Task<string?> GetRoleAsync(User user, CancellationToken cancellationToken = default) =>
        await _roles.IsAdminAsync(user.EmployeeCode, cancellationToken) ? AccountRoles.Admin : null;

    private async Task<UserDto> ToDtoAsync(User user, string? role, CancellationToken cancellationToken = default)
    {

        bool isManager = await _db.Users.AnyAsync(u =>
            u.ManagerCode == user.EmployeeCode &&
            u.IsActive, cancellationToken);

        bool isProjectManager = await _db.Users.AnyAsync(u =>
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
