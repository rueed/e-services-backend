using Microsoft.EntityFrameworkCore;
using System.ComponentModel.DataAnnotations.Schema;

namespace TimeSheetSystem.Models;

[Index(nameof(TimesheetId), nameof(TaskId), IsUnique = true)]
public class TimeSheetEntry
{
    public int Id { get; set; }

    public int TimesheetId { get; set; }

    public int TaskId { get; set; }

    public int Minutes { get; set; }

    [ForeignKey(nameof(TimesheetId))]
    public TimeSheet Timesheet { get; set; } = null!;

    [ForeignKey(nameof(TaskId))]
    public AvailableTask Task { get; set; } = null!;
}