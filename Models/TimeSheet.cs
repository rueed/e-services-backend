using Microsoft.EntityFrameworkCore;
using System.ComponentModel.DataAnnotations;
using TimeSheetSystem.Models;

namespace TimeSheetSystem.Models;

[Index(nameof(EmployeeId), nameof(WorkDate), IsUnique = true)]
public class TimeSheet
{
    public int Id { get; set; }

    public int EmployeeId { get; set; }

    public DateOnly WorkDate { get; set; }

    public DateOnly WeekStartDate { get; set; }

    [MaxLength(10)]
    public string Status { get; set; } = "Draft";

    public DateTime? SubmittedAt { get; set; }

    public DateTime? ReviewedAt { get; set; }

    public int? ApprovedBy { get; set; }

    public ICollection<TimeSheetEntry> Entries
    { get; set; } = new List<TimeSheetEntry>();
}