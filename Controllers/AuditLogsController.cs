using PerformanceApi.DTOs.AuditLogs;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PerformanceApi.Data;
using PerformanceApi.Models;
using PerformanceApi.Services;

namespace PerformanceApi.Controllers;

[ApiController]
[Authorize(Roles = AccountRoles.Admin)]
[Route("api/admin/audit-logs")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AuditLogsController(AppDbContext db) : ControllerBase
{
    
   

    // GET: All audit logs
    [HttpGet]
    public async Task<IActionResult> List(
       [FromQuery] AuditLogFilters filters, CancellationToken ct)
    {
        long offset = (filters.Page - 1L) * filters.PageSize;

        if (filters.FromDate > filters.ToDate || offset > int.MaxValue)
            return BadRequest(new
            {
                message = "Invalid date range or page offset."
            });

        var query = db.AuditLogs.AsNoTracking();

        // Search
        if (filters.Search?.Trim() is { Length: > 0 } term)
        {
            query = query.Where(x =>
                x.PerformedByName.Contains(term) ||
                x.PerformedByEmployeeCode.Contains(term) ||
                x.EntityName.Contains(term) ||
                x.EntityId.Contains(term) ||
                (x.Details != null && x.Details.Contains(term)));
        }

        // Filters
        if (filters.Action != null)
            query = query.Where(x => x.Action == filters.Action);

        if (filters.EntityType != null)
            query = query.Where(x => x.EntityType == filters.EntityType);

        if (filters.FromDate is { } from)
        {
            var start = from.ToDateTime(TimeOnly.MinValue);
            query = query.Where(x => x.OccurredAt >= start);
        }

        if (filters.ToDate is { } to)
        {
            var end = to.ToDateTime(TimeOnly.MaxValue);
            query = query.Where(x => x.OccurredAt <= end);
        }

        // Pagination and Sorting
        var totalCount = await query.CountAsync(ct);

        var rows = await query
            .OrderByDescending(x => x.OccurredAt)
            .ThenByDescending(x => x.Id)
            .Skip((int)offset)
            .Take(filters.PageSize)
            .ToListAsync(ct);

        return Ok(new
        {
            filters.Page,
            filters.PageSize,
            totalCount,
            items = rows.Select(Project)
        });
    }

    // GET: Single audit log
    [HttpGet("{id:long}")]
    public async Task<IActionResult> Get(long id, CancellationToken ct)
    {
        var row = await db.AuditLogs.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == id, ct);

        return row == null ? NotFound() : Ok(Project(row));
    }

    // Prepare response data
    private static object Project(AuditLog row) => new
    {
        row.Id,
        row.PerformedByUserId,
        row.PerformedByEmployeeCode,
        row.PerformedByName,
        row.Action,
        row.EntityType,
        row.EntityId,
        row.EntityName,
        row.Result,
        row.Details,

        occurredAt = DateTime.SpecifyKind(
            row.OccurredAt, DateTimeKind.Utc),

        oldValues = JsonSerializer.Deserialize<JsonElement>(
            row.OldValues ?? "null"),

        newValues = JsonSerializer.Deserialize<JsonElement>(
            row.NewValues ?? "null")
    };
}
