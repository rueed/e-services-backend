using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using PerformanceApi.Data;
using PerformanceApi.Models;

namespace PerformanceApi.Services;

public sealed class BrowserSessionGroupService(AppDbContext db)
{
    public sealed record ResolvedGroup(BrowserSessionGroup Group, string CookieValue);

    public async Task<ResolvedGroup> ResolveAsync(string? cookieValue, DateTime expiresAt,
        CancellationToken cancellationToken)
    {
        if (TryHashCookie(cookieValue, out var secretHash))
        {
            // One round trip. Only use group state read after taking logout's lock.
            var rows = await db.BrowserSessionGroups.FromSqlRaw("""
                DECLARE @id uniqueidentifier = (
                    SELECT Id FROM BrowserSessionGroups WHERE SecretHash = {0}
                );
                IF @id IS NOT NULL
                BEGIN
                    DECLARE @resource nvarchar(255) = N'PerformanceHub.BrowserGroup.' +
                        LOWER(REPLACE(CONVERT(nvarchar(36), @id), N'-', N''));
                """ + LockSql + """
                END;
                SELECT Id, SecretHash, CreatedAt, ExpiresAt, RevokedAt
                FROM BrowserSessionGroups WHERE Id = @id AND SecretHash = {0};
                """, secretHash).ToListAsync(cancellationToken);
            var group = rows.SingleOrDefault();
            if (group != null && group.RevokedAt == null && group.ExpiresAt > DateTime.UtcNow)
            {
                return new ResolvedGroup(group, cookieValue!);
            }
        }

        // EF orders the group before its sessions in the caller's atomic save.
        var secret = RandomNumberGenerator.GetBytes(32);
        var newCookie = Convert.ToBase64String(secret).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var newGroup = new BrowserSessionGroup
        {
            Id = Guid.NewGuid(),
            SecretHash = SHA256.HashData(secret),
            CreatedAt = DateTime.UtcNow,
            ExpiresAt = expiresAt
        };
        db.BrowserSessionGroups.Add(newGroup);
        return new ResolvedGroup(newGroup, newCookie);
    }

    public static bool TryHashCookie(string? cookieValue, out byte[] hash)
    {
        hash = [];
        if (cookieValue is not { Length: 43 }) return false;
        try
        {
            var secret = Convert.FromBase64String(cookieValue.Replace('-', '+').Replace('_', '/') + "=");
            if (secret.Length != 32) return false;
            hash = SHA256.HashData(secret);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private const string LockSql = """
        DECLARE @result int;
        EXEC @result = sys.sp_getapplock
            @Resource = @resource,
            @LockMode = N'Exclusive', @LockOwner = N'Transaction', @LockTimeout = 10000;
        IF @result < 0 THROW 51003, 'Browser session group lock unavailable.', 1;
        """;

    public static Task AcquireLockAsync(AppDbContext db, Guid groupId, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlRawAsync("DECLARE @resource nvarchar(255) = {0};" + LockSql,
            new object[] { "PerformanceHub.BrowserGroup." + groupId.ToString("N") }, cancellationToken);
}
