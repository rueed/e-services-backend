using Microsoft.EntityFrameworkCore;
using System.ComponentModel.DataAnnotations.Schema;

namespace TimeSheetSystem.Models;

[PrimaryKey(nameof(ProjectId), nameof(ManagerId))]
public class ProjectManagerAssignment
{
    [ForeignKey(nameof(ProjectId))]
    public int ProjectId { get; set; }

    public int ManagerId { get; set; }

    public int AssignedBy { get; set; }

    public DateTime AssignedAt { get; set; } = DateTime.UtcNow;

    public Project Project { get; set; } = null!;
}