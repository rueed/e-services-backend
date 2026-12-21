using System.ComponentModel.DataAnnotations;

namespace PerformanceApi.Models;

// Independent historical snapshots, intentionally without navigation properties.
public sealed class AuditLog
{
    public long Id { get; init; }
    public int PerformedByUserId { get; init; }
    public required string PerformedByEmployeeCode { get; init; }
    public required string PerformedByName { get; init; }
    [MaxLength(64)] public required string Action { get; init; }
    [MaxLength(32)] public required string EntityType { get; init; }
    [MaxLength(100)] public required string EntityId { get; init; }
    public required string EntityName { get; init; }
    public string? OldValues { get; init; }
    public string? NewValues { get; init; }
    public DateTime OccurredAt { get; init; }
    [MaxLength(16)] public string Result { get; init; } = "Success";
    public string? Details { get; init; }
}
