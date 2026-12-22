using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PerformanceApi.Data;
using PerformanceApi.Services;

namespace PerformanceApi.Controllers;

// Read-only list of the Performance emails the system tried to send (Admin / HR only).
[ApiController, Authorize(Roles = AccountRoles.Admin), Route("api/email-logs")]
public class EmailLogsController(AppDbContext db) : ControllerBase
{
    private const int Limit = 100;

    // GET /api/email-logs -> the last 100 attempts, most recent first
    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken cancellationToken)
    {
        var rows = await db.EmailLogs.AsNoTracking()
            .OrderByDescending(log => log.SentAt).ThenByDescending(log => log.Id)
            .Take(Limit)
            .Select(log => new EmailLogDto(
                log.Id,
                log.RecipientEmployeeCode,
                log.Recipient == null ? null : log.Recipient.FullName,
                log.RecipientEmail,
                log.Subject,
                log.RelatedAction,
                log.Status.ToString(),
                log.ErrorMessage,
                log.SentAt))
            .ToListAsync(cancellationToken);

        return Ok(rows);
    }

    public sealed record EmailLogDto(
        long Id,
        string? RecipientEmployeeCode,
        string? RecipientName,
        string RecipientEmail,
        string Subject,
        string RelatedAction,
        string Status,
        string? ErrorMessage,
        DateTime SentAt);
}
