using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PerformanceApi.Data;
using PerformanceApi.Models;
using PerformanceApi.Services;

namespace PerformanceApi.Controllers;

[ApiController, Authorize(Roles = AccountRoles.Admin), Route("api/admin/activity-logs")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AdminActivityLogsController(AppDbContext db) : ControllerBase
{
    public sealed class Filters : IValidatableObject
    {
        [StringLength(50)] public string? EmployeeCode { get; init; }
        [StringLength(32)] public string? ActivityType { get; init; }
        [StringLength(100)] public string? ServiceName { get; init; }
        [StringLength(16)] public string? Result { get; init; }
        public DateOnly? FromDate { get; init; }
        public DateOnly? ToDate { get; init; }

        public IEnumerable<ValidationResult> Validate(ValidationContext context)
        {
            if (FromDate > ToDate) yield return new("FromDate must precede or equal ToDate.");
            if (ActivityType != null && !ActivityLogService.Types.Contains(ActivityType, StringComparer.OrdinalIgnoreCase))
                yield return new("Unknown activity type.");
            if (Result != null && !ActivityLogService.Results.Contains(Result, StringComparer.OrdinalIgnoreCase))
                yield return new("Unknown result.");
            if (EmployeeCode?.Any(char.IsControl) == true || ServiceName?.Any(char.IsControl) == true)
                yield return new("Invalid filter.");
        }
    }

    private IOrderedQueryable<ActivityLog> Query(Filters f)
    {
        var q = db.ActivityLogs.AsNoTracking();
        if (f.EmployeeCode != null) q = q.Where(x => x.EmployeeCode == f.EmployeeCode.Trim());
        if (f.ServiceName != null) q = q.Where(x => x.ServiceName == f.ServiceName.Trim());
        if (f.ActivityType != null) q = q.Where(x => x.ActivityType == f.ActivityType);
        if (f.Result != null) q = q.Where(x => x.Result == f.Result);
        if (f.FromDate is {} from)
        {
            var start = from.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
            q = q.Where(x => x.OccurredAt >= start);
        }
        if (f.ToDate is {} to && to != DateOnly.MaxValue)
        {
            var end = to.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
            q = q.Where(x => x.OccurredAt < end);
        }
        return q.OrderByDescending(x => x.OccurredAt).ThenByDescending(x => x.Id);
    }

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] Filters filters, CancellationToken ct,
        [FromQuery, Range(1, int.MaxValue)] int page = 1, [FromQuery, Range(1, 100)] int pageSize = 25)
    {
        long offset = (page - 1L) * pageSize;
        if (offset > int.MaxValue) return BadRequest("Page offset too large.");
        var query = Query(filters);
        var totalRecords = await query.LongCountAsync(ct);
        var records = await query.Skip((int)offset).Take(pageSize).ToListAsync(ct);
        return Ok(new { records, totalRecords, currentPage = page, pageSize, totalPages = (totalRecords + pageSize - 1) / pageSize });
    }

    [HttpGet("export")]
    public async Task Export([FromQuery] Filters filters, CancellationToken ct)
    {
        Response.ContentType = "text/csv; charset=utf-8";
        Response.Headers.ContentDisposition = "attachment; filename=activity-logs.csv";
        await using var writer = new StreamWriter(Response.Body, new UTF8Encoding(true), leaveOpen: true);
        await writer.WriteLineAsync("Id,UserId,EmployeeCode,EmployeeName,SessionId,ActivityType,ServiceName,OccurredAt,Result,Details,AttemptedIdentifierMasked");
        await foreach (var x in Query(filters).AsAsyncEnumerable().WithCancellation(ct))
        {
            string?[] fields = [x.Id.ToString(), x.UserId?.ToString(), x.EmployeeCode, x.EmployeeName,
                x.SessionId?.ToString(), x.ActivityType, x.ServiceName, x.OccurredAt.ToString("O", CultureInfo.InvariantCulture),
                x.Result, x.Details, x.AttemptedIdentifierMasked];
            await writer.WriteLineAsync(string.Join(",", fields.Select(Csv)));
        }
    }

    private static string Csv(string? value)
    {
        var text = value ?? "";
        if (text.TrimStart().FirstOrDefault() is '=' or '+' or '-' or '@' || text.FirstOrDefault() is '\t' or '\r' or '\n')
            text = "'" + text;
        return "\"" + text.Replace("\"", "\"\"") + "\"";
    }
}
