using Microsoft.EntityFrameworkCore;

namespace TimeSheetSystem.Models;

public class TimeSheetDbContext : DbContext
{
    public TimeSheetDbContext(
        DbContextOptions<TimeSheetDbContext> options)
        : base(options)
    {
    }

    public DbSet<TimeSheet> Timesheets { get; set; }

    public DbSet<TimeSheetEntry> TimesheetEntry { get; set; }

    public DbSet<AvailableTask> AvailableTasks { get; set; }

    public DbSet<TaskAssignment> TaskAssignments { get; set; }

    public DbSet<Project> Projects { get; set; }

    public DbSet<ProjectManagerAssignment> ProjectManagerAssignments
    { get; set; }
}