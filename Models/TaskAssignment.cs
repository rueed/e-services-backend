using Microsoft.EntityFrameworkCore;
using System.ComponentModel.DataAnnotations.Schema;

namespace TimeSheetSystem.Models;

[PrimaryKey(nameof(TaskId), nameof(EmployeeId))]
public class TaskAssignment
{
    public int TaskId { get; set; }

    public int EmployeeId { get; set; }

    public int? AssignedBy { get; set; }

    public DateTime AssignedAt { get; set; } = DateTime.UtcNow;

    [ForeignKey(nameof(TaskId))]
    public AvailableTask Task { get; set; } = null!;
}