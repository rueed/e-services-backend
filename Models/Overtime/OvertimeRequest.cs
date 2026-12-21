using System.ComponentModel.DataAnnotations;
using TimeSheetSystem.Models;

namespace PerformanceApi.Models;

public class OvertimeRequest
{
    public int Id { get; set; }

    public int EmployeeId { get; set; }

    public int? ProjectId { get; set; }

    [MaxLength(20)]
    public string OvertimeType { get; set; } = string.Empty;

    public DateTime StartDateTime { get; set; }
    public DateTime EndDateTime { get; set; }

    public int TotalMinutes { get; set; }

    [Required]
    [MaxLength(500)]
    public string Reason { get; set; } = string.Empty;

    [Required]
    [MaxLength(32)]
    public string Status { get; set; } = "Submitted";

    public DateTime SubmittedAt { get; set; } = DateTime.UtcNow;

    public int? ReviewedBy { get; set; }

    public DateTime? ReviewedAt { get; set; }
    [MaxLength(20)]
    public string? CompensationType { get; set; }

    [MaxLength(500)]
    public string? RejectionReason { get; set; }

    // Navigation property for the selected project.
    public Project? Project { get; set; }
}
