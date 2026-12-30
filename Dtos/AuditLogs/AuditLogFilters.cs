using System.ComponentModel.DataAnnotations;

namespace PerformanceApi.DTOs.AuditLogs;

public sealed class AuditLogFilters
{
    [Range(1, int.MaxValue)]
    public int Page { get; init; } = 1;

    [Range(1, 100)]
    public int PageSize { get; init; } = 25;

    [MaxLength(200)]
    public string? Search { get; init; }

    [MaxLength(64)]
    public string? Action { get; init; }

    [MaxLength(32)]
    public string? EntityType { get; init; }

    public DateOnly? FromDate { get; init; }

    public DateOnly? ToDate { get; init; }
}