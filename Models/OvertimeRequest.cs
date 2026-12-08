using System.ComponentModel.DataAnnotations;
using TimeSheetSystem.Models;

namespace PerformanceApi.Models;

public class OvertimeRequest
{
    public int Id { get; set; }

    public int EmployeeId { get; set; }

    public int ProjectId { get; set; }

    public DateOnly StartDate { get; set; }

    public DateOnly EndDate { get; set; }

    public TimeOnly StartTime { get; set; }

    public TimeOnly EndTime { get; set; }

    // Total calculated overtime across all selected days.
    public int TotalMinutes { get; set; }

    [Required]
    [MaxLength(500)]
    public string Reason { get; set; } = string.Empty;

    [Required]
    [MaxLength(20)]
    public string Status { get; set; } = "Submitted";

    public DateTime SubmittedAt { get; set; } = DateTime.UtcNow;

    public int? ApprovedBy { get; set; }

    public DateTime? ApprovedAt { get; set; }

    [MaxLength(500)]
    public string? RejectionReason { get; set; }

    // Navigation property for the selected project.
    public Project Project { get; set; } = null!;
}
