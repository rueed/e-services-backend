using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using PerformanceApi.Data;
using PerformanceApi.Models;

namespace PerformanceApi.Services;

public sealed class ActivityLogService(IDbContextFactory<AppDbContext> factory, ILogger<ActivityLogService> logger)
{
    public static readonly string[] Types = ["Login Attempt", "Login Success", "Login Failed", "Logout",
        "Session Expired", "Session Revoked", "Service Opened", "Access Denied", "Service Permission Changed",
        "Service Management Changed"];
    public static readonly string[] Results = ["Attempt", "Success", "Failed", "Denied"];

    public static Guid? SessionId(ClaimsPrincipal principal) =>
        Guid.TryParse(principal.FindFirst("jti")?.Value, out var id) && id != Guid.Empty ? id : null;

    // A separate context keeps failed audit writes out of subsequent business transactions.
    private async Task WriteAsync(Func<AppDbContext, Task> stage)
    {
        try
        {
            await using var db = await factory.CreateDbContextAsync();
            db.Database.SetCommandTimeout(5);
            await stage(db);
            await db.SaveChangesAsync();
        }
        catch (Exception ex)
        {
            logger.LogWarning("Activity logging failed ({ErrorType}).", ex.GetType().Name);
        }
    }

    private Task RecordAsync(User? user, string type, string result, Guid? session = null,
        string? service = null, string? identifier = null, DateTime? at = null, DateTime? expires = null,
        string? details = null) =>
        WriteAsync(db =>
        {
            db.ActivityLogs.Add(new ActivityLog
            {
                UserId = user?.Id, EmployeeCode = user?.EmployeeCode, EmployeeName = user?.FullName,
                ActivityType = type, Result = result, SessionId = session, ServiceName = service,
                OccurredAt = at ?? DateTime.UtcNow, ExpiresAt = expires, Details = details,
                SessionVersion = expires.HasValue ? user?.TokenVersion : null,
                AttemptedIdentifierMasked = user != null || identifier == null ? null :
                    identifier.Length > 2 && char.IsAsciiLetter(identifier[0]) ? identifier[0] + "***" : "***"
            });
            return Task.CompletedTask;
        });

    public Task LoginAttemptAsync(User? user, string identifier, DateTime at) =>
        RecordAsync(user, "Login Attempt", "Attempt", identifier: identifier, at: at);

    public Task LoginFailedAsync(User? user, string identifier) =>
        RecordAsync(user, "Login Failed", "Failed", identifier: identifier);

    public Task LoginSuccessAsync(User user, Guid session, DateTime expires) =>
        RecordAsync(user, "Login Success", "Success", session, expires: expires);

    public static void StageLoginSuccess(AppDbContext db, User user, Guid session, DateTime expires)
    {
        db.ActivityLogs.Add(new ActivityLog
        {
            UserId = user.Id, EmployeeCode = user.EmployeeCode, EmployeeName = user.FullName,
            ActivityType = "Login Success", Result = "Success", SessionId = session,
            OccurredAt = DateTime.UtcNow, ExpiresAt = expires, SessionVersion = user.TokenVersion
        });
    }

    public static void StageBrowserWideLogout(AppDbContext db, User initiatingUser, Guid initiatingSession,
        IEnumerable<(Guid SessionId, User User)> otherSessions)
    {
        var now = DateTime.UtcNow;
        db.ActivityLogs.Add(new ActivityLog
        {
            UserId = initiatingUser.Id, EmployeeCode = initiatingUser.EmployeeCode,
            EmployeeName = initiatingUser.FullName, SessionId = initiatingSession,
            ActivityType = "Logout", Result = "Success", OccurredAt = now,
            Details = "Browser-wide logout"
        });
        foreach (var (sessionId, user) in otherSessions)
        {
            db.ActivityLogs.Add(new ActivityLog
            {
                UserId = user.Id, EmployeeCode = user.EmployeeCode, EmployeeName = user.FullName,
                SessionId = sessionId, ActivityType = "Session Revoked", Result = "Success",
                OccurredAt = now, Details = "Browser-wide logout"
            });
        }
    }

    public Task ServiceAsync(User user, Guid? session, string? name, bool allowed) =>
        RecordAsync(user, allowed ? "Service Opened" : "Access Denied", allowed ? "Success" : "Denied", session, name);

    public Task ServicePermissionChangedAsync(User administrator, Guid? session, string service,
        string action, string? affectedEmployeeCode = null) =>
        RecordAsync(administrator, "Service Permission Changed", "Success", session, service,
            details: affectedEmployeeCode == null ? action : $"{action}; employee={affectedEmployeeCode}");

    public Task ServiceManagementChangedAsync(User administrator, Guid? session, string service,
        string action, string? details = null)
    {
        var message = details == null ? action : $"{action}; {details}";
        return RecordAsync(administrator, "Service Management Changed", "Success", session, service,
            details: message.Length <= 100 ? message : message[..100]);
    }

    // Use the caller's transaction so a failed audit insert also rolls back the revocation.
    public static async Task RecordReplacementAsync(AppDbContext db, int id, Guid session, CancellationToken cancellationToken)
    {
        var user = await db.Users.AsNoTracking().SingleAsync(u => u.Id == id, cancellationToken);
        db.ActivityLogs.Add(new ActivityLog
        {
            UserId = id, EmployeeCode = user.EmployeeCode, EmployeeName = user.FullName,
            SessionId = session, ActivityType = "Session Revoked", Result = "Success",
            OccurredAt = DateTime.UtcNow, Details = "Replaced by new login"
        });
        await db.SaveChangesAsync(cancellationToken);
    }

    public Task LogoutAsync(int id, Guid session) =>
        WriteAsync(async db =>
        {
            var user = await db.Users.AsNoTracking().SingleAsync(u => u.Id == id);
            db.ActivityLogs.Add(new ActivityLog
            {
                UserId = id, EmployeeCode = user.EmployeeCode, EmployeeName = user.FullName,
                SessionId = session, ActivityType = "Logout", Result = "Success", OccurredAt = DateTime.UtcNow
            });
        });
    public Task RevokeAsync(int id, string reason, int? version = null) => CloseAsync(id, reason, version);

    public Task ReconcileAsync() => CloseAsync(null, null, null);

    private Task CloseAsync(int? id, string? reason, int? version) => WriteAsync(async db =>
    {
        var now = DateTime.UtcNow;
        var sessions = from login in db.ActivityLogs.AsNoTracking()
                       join user in db.Users on login.UserId equals user.Id
                       where login.ActivityType == "Login Success" && login.SessionId != null &&
                           (id == null || user.Id == id) && (version == null || login.SessionVersion == version) &&
                           (login.ExpiresAt <= now || login.SessionVersion < user.TokenVersion) &&
                           !db.RevokedSessions.Any(s => s.SessionId == login.SessionId) &&
                           !db.ActivityLogs.Any(end => end.SessionId == login.SessionId &&
                               (end.ActivityType == "Logout" || end.ActivityType == "Session Expired" || end.ActivityType == "Session Revoked"))
                       select login;
        // The filtered unique index also arbitrates concurrent workers and logout races.
        foreach (var login in await sessions.ToListAsync())
        {
            bool expired = login.ExpiresAt <= now;
            db.ActivityLogs.Add(new ActivityLog
            {
                UserId = login.UserId, EmployeeCode = login.EmployeeCode, EmployeeName = login.EmployeeName,
                SessionId = login.SessionId, OccurredAt = expired ? login.ExpiresAt!.Value : now,
                ActivityType = expired ? "Session Expired" : "Session Revoked", Result = "Success",
                Details = expired ? null : reason ?? "Token version changed"
            });
        }
    });
}

public sealed class SessionExpiryWorker(IServiceScopeFactory scopes) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        do
        {
            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<ActivityLogService>().ReconcileAsync();
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
