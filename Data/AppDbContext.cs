using Microsoft.EntityFrameworkCore;
using PerformanceApi.Models;
using TimeSheetSystem.Models;

namespace PerformanceApi.Data;

public class AppDbContext : DbContext
{
    // The constructor receives the options (database provider, connection string...)
    // from Program.cs and passes them to the base DbContext.
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }

    // Ruaa: Objectives and Evaluations
    public DbSet<Objective> Objectives { get; set; }
    public DbSet<Evaluation> Evaluations { get; set; }

    // Jana: Users, Departments, Roles, Permissions
    public DbSet<User> Users => Set<User>();
    public DbSet<Department> Departments => Set<Department>();
    public DbSet<RoleEntity> Roles => Set<RoleEntity>();
    public DbSet<UsersRole> UsersRoles => Set<UsersRole>();
    public DbSet<ServicesPermission> ServicesPermissions => Set<ServicesPermission>();
    // Timesheet-overtime and Project Management
public DbSet<TimeSheet> Timesheets { get; set; }
public DbSet<TimeSheetEntry> TimesheetEntry { get; set; }
public DbSet<AvailableTask> AvailableTasks { get; set; }
public DbSet<TaskAssignment> TaskAssignments { get; set; }
public DbSet<Project> Projects { get; set; }
public DbSet<OvertimeRequest> OvertimeRequests { get; set; }
public DbSet<ProjectManagerAssignment> ProjectManagerAssignments { get; set; }
public DbSet<OvertimeHistoryEvent> OvertimeHistoryEvents => Set<OvertimeHistoryEvent>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // Timesheet relationships

        modelBuilder.Entity<TimeSheet>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(t => t.EmployeeId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<TimeSheet>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(t => t.ApprovedBy)
            .OnDelete(DeleteBehavior.Restrict);

        // Task assignment relationships

        modelBuilder.Entity<TaskAssignment>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(t => t.EmployeeId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<TaskAssignment>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(t => t.AssignedBy)
            .OnDelete(DeleteBehavior.Restrict);

        // Project relationships

        modelBuilder.Entity<Project>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(p => p.CreatedBy)
            .OnDelete(DeleteBehavior.Restrict);

        // Project manager assignment relationships

        modelBuilder.Entity<ProjectManagerAssignment>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(p => p.ManagerId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<ProjectManagerAssignment>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(p => p.AssignedBy)
            .OnDelete(DeleteBehavior.Restrict);

        // Task creator relationship

        modelBuilder.Entity<AvailableTask>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(t => t.CreatedByManagerId)
            .OnDelete(DeleteBehavior.Restrict);

// Overtime relationships ==========

modelBuilder.Entity<OvertimeHistoryEvent>(entity =>
{
    entity.Property(entry => entry.Action).HasConversion<string>().HasMaxLength(20);
    entity.HasIndex(entry => new { entry.OvertimeRequestId, entry.ActionAtUtc, entry.Id });
    entity.HasOne(entry => entry.OvertimeRequest)
        .WithMany()
        .HasForeignKey(entry => entry.OvertimeRequestId)
        .OnDelete(DeleteBehavior.Restrict);
    entity.HasOne<User>()
        .WithMany()
        .HasForeignKey(entry => entry.ActorId)
        .OnDelete(DeleteBehavior.Restrict);
});

// Keep Rejected valid for historical rows and the existing review API.
// 4 status are allowed regardless of the overtime type 
modelBuilder.Entity<OvertimeRequest>()
    .ToTable(table => table.HasCheckConstraint("CK_OvertimeRequests_Status", """
        [Status] IN ('Submitted', 'ReturnedByManager', 'Approved', 'Rejected')
        OR ([OvertimeType] = 'Project' AND [Status] IN ('ApprovedByManager', 'ReturnedByProjectManager'))
        """));


modelBuilder.Entity<OvertimeRequest>()
    .HasOne<User>()
    .WithMany()
    .HasForeignKey(x => x.EmployeeId)
    .OnDelete(DeleteBehavior.Restrict);

modelBuilder.Entity<OvertimeRequest>()
    .HasOne(x => x.Project)
    .WithMany()
    .HasForeignKey(x => x.ProjectId)
    .IsRequired(false)
    .OnDelete(DeleteBehavior.Restrict);

modelBuilder.Entity<OvertimeRequest>()
    .HasOne<User>()
    .WithMany()
    .HasForeignKey(x => x.ReviewedBy)
    .OnDelete(DeleteBehavior.Restrict);



//=====================
//=====================
        // Ruaa: Score has up to 5 digits, 2 after the decimal point (e.g. 100.00)
        modelBuilder.Entity<Evaluation>()
            .Property(e => e.Score)
            .HasPrecision(5, 2);

        modelBuilder.Entity<Department>(entity =>
        {
            entity.Property(d => d.Name).IsRequired().HasMaxLength(100);
            entity.HasIndex(d => d.Name).IsUnique();
        });

        modelBuilder.Entity<User>(entity =>
        {
            entity.Property(u => u.EmployeeCode).IsRequired().HasMaxLength(50);
            entity.HasAlternateKey(u => u.EmployeeCode);

            entity.Property(u => u.FullName).IsRequired().HasMaxLength(150);
            entity.Property(u => u.DisplayName).IsRequired().HasMaxLength(150);
            entity.Property(u => u.Email).IsRequired().HasMaxLength(200);
            entity.Property(u => u.Position).IsRequired().HasMaxLength(150);

            entity.HasIndex(u => u.Email).IsUnique();

            entity.Property(u => u.PasswordHash).IsRequired();

            entity.Property(u => u.ManagerCode).HasMaxLength(50);
            entity.Property(u => u.ProjectManagerCode).HasMaxLength(50);
            entity.Property(u => u.ManagerName).HasMaxLength(150);
            entity.Property(u => u.ManagerEmail).HasMaxLength(200);

            entity.HasOne(u => u.Department)
                  .WithMany()
                  .HasForeignKey(u => u.DepartmentId)
                  .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne<User>()
                  .WithMany()
                  .HasForeignKey(u => u.ManagerCode)
                  .HasPrincipalKey(u => u.EmployeeCode)
                  .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne<User>()
                  .WithMany()
                  .HasForeignKey(u => u.ProjectManagerCode)
                  .HasPrincipalKey(u => u.EmployeeCode)
                  .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<RoleEntity>(entity =>
        {
            entity.ToTable("Role");

            entity.HasKey(r => r.RoleId);
            entity.Property(r => r.RoleName).IsRequired().HasMaxLength(50);
            entity.HasIndex(r => r.RoleName).IsUnique();

            entity.HasData(new RoleEntity
            {
                RoleId = 1,
                RoleName = "Admin"
            });
        });

        modelBuilder.Entity<UsersRole>(entity =>
        {
            entity.ToTable("UsersRole");

            entity.HasKey(ur => new { ur.EmployeeCode, ur.RoleId });

            entity.HasOne(ur => ur.User)
                  .WithMany()
                  .HasForeignKey(ur => ur.EmployeeCode)
                  .HasPrincipalKey(u => u.EmployeeCode)
                  .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(ur => ur.Role)
                  .WithMany()
                  .HasForeignKey(ur => ur.RoleId)
                  .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ServicesPermission>(entity =>
        {
            entity.ToTable("ServicesPermission");

            entity.HasKey(sp => sp.Id);
            entity.Property(sp => sp.Service).IsRequired().HasMaxLength(100);
            entity.Property(sp => sp.EmployeeCode).IsRequired().HasMaxLength(50);

            entity.HasIndex(sp => new { sp.EmployeeCode, sp.Service }).IsUnique();

            entity.HasOne(sp => sp.User)
                  .WithMany()
                  .HasForeignKey(sp => sp.EmployeeCode)
                  .HasPrincipalKey(u => u.EmployeeCode)
                  .OnDelete(DeleteBehavior.Restrict);
        });
    }
}
