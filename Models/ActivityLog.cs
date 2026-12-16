using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace PerformanceApi.Models;

public sealed class ActivityLog
{
    public long Id { get; init; }
    public int? UserId { get; init; }
    [MaxLength(50)] public string? EmployeeCode { get; init; }
    [MaxLength(150)] public string? EmployeeName { get; init; }
    public Guid? SessionId { get; init; }
    [MaxLength(32)] public required string ActivityType { get; init; }
    [MaxLength(100)] public string? ServiceName { get; init; }
    public DateTime OccurredAt { get; init; }
    [MaxLength(16)] public required string Result { get; init; }
    [MaxLength(100)] public string? Details { get; init; }
    [MaxLength(16)] public string? AttemptedIdentifierMasked { get; init; }
    [JsonIgnore] public DateTime? ExpiresAt { get; init; }
    [JsonIgnore] public int? SessionVersion { get; init; }
}
