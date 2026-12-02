using Microsoft.EntityFrameworkCore;
using System.ComponentModel.DataAnnotations;

namespace TimeSheetSystem.Models;

public class Project
{
    public int Id { get; set; }

    [MaxLength(200)]
    public string Name { get; set; } = string.Empty;

    [MaxLength(500)]
    public string Description { get; set; } = string.Empty;

    [Precision(18, 2)]
    public decimal TotalHours { get; set; }

    public DateOnly? StartDate { get; set; }

    public DateOnly? EndDate { get; set; }

    public int CreatedBy { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public bool IsActive { get; set; } = true;

    public ICollection<ProjectManagerAssignment> ManagerAssignments
    { get; set; } = new List<ProjectManagerAssignment>();

    public ICollection<AvailableTask> Tasks
    { get; set; } = new List<AvailableTask>();
}