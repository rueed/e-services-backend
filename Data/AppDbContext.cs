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

    public DbSet<RevokedSession> RevokedSessions => Set<RevokedSession>();
    public DbSet<ActivityLog> ActivityLogs => Set<ActivityLog>();
    public DbSet<BrowserSessionGroup> BrowserSessionGroups => Set<BrowserSessionGroup>();
    public DbSet<BrowserGroupSession> BrowserGroupSessions => Set<BrowserGroupSession>();

    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    private void CheckAppendOnlyLogs()
    {
        if (ChangeTracker.Entries<AuditLog>().Any(e => e.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Audit logs are append-only.");
        if (ChangeTracker.Entries<ActivityLog>().Any(e => e.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Activity logs are append-only.");
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        CheckAppendOnlyLogs();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        CheckAppendOnlyLogs();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    // Ruaa: Objectives (with their ratings) and their history
    public DbSet<Objective> Objectives { get; set; }
    public DbSet<HistoryEntry> HistoryEntries { get; set; }
    public DbSet<PerformanceYear> PerformanceYears => Set<PerformanceYear>();
    public DbSet<EvaluationNotice> EvaluationNotices => Set<EvaluationNotice>();

    // Jana: Users, Departments, Roles, Permissions
    public DbSet<User> Users => Set<User>();
    public DbSet<PasswordSetupToken> PasswordSetupTokens => Set<PasswordSetupToken>();
    public DbSet<Department> Departments => Set<Department>();
    public DbSet<RoleEntity> Roles => Set<RoleEntity>();
    public DbSet<UsersRole> UsersRoles => Set<UsersRole>();
    public DbSet<ServicesPermission> ServicesPermissions => Set<ServicesPermission>();
    public IQueryable<ServicesPermission> EligibleSelections => ServicesPermissions
        .Where(p => p.IsAllowed && p.User!.IsActive && !p.User.IsDeleted);

    public DbSet<ConfiguredService> ConfiguredServices => Set<ConfiguredService>();

    // Sereen: Timesheet, Overtime and Project Management
    public DbSet<TimeSheet> Timesheets { get; set; }
    public DbSet<TimeSheetEntry> TimesheetEntry { get; set; }
    public DbSet<AvailableTask> AvailableTasks { get; set; }
    public DbSet<TaskAssignment> TaskAssignments { get; set; }
    public DbSet<Project> Projects { get; set; }
    public DbSet<ProjectManagerAssignment> ProjectManagerAssignments { get; set; }
    public DbSet<OvertimeRequest> OvertimeRequests { get; set; }
    public DbSet<OvertimeHistoryEvent> OvertimeHistoryEvents => Set<OvertimeHistoryEvent>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<AuditLog>(log =>
        {
            log.HasIndex(x => new { x.OccurredAt, x.Id });
            log.HasIndex(x => new { x.Action, x.OccurredAt, x.Id });
            log.HasIndex(x => new { x.EntityType, x.OccurredAt, x.Id });
            log.HasIndex(x => new { x.PerformedByUserId, x.OccurredAt, x.Id });
            log.HasIndex(x => new { x.EntityType, x.EntityId, x.OccurredAt, x.Id });

            // Relationship with Users
            log.HasOne<User>()
                .WithMany()
                .HasForeignKey(x => x.PerformedByUserId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<RevokedSession>(session =>
        {
            session.HasKey(x => x.SessionId);
            session.Property(x => x.SessionId).ValueGeneratedNever();
            session.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.NoAction);
            session.HasIndex(x => x.ExpiresAt);
        });

        modelBuilder.Entity<BrowserSessionGroup>(group =>
        {
            group.ToTable("BrowserSessionGroups");
            group.HasKey(value => value.Id);
            group.Property(value => value.Id).ValueGeneratedNever();
            group.Property(value => value.SecretHash).HasColumnType("binary(32)").IsRequired();
            group.Property(value => value.CreatedAt).HasColumnType("datetime2");
            group.Property(value => value.ExpiresAt).HasColumnType("datetime2");
            group.Property(value => value.RevokedAt).HasColumnType("datetime2");
            group.HasIndex(value => value.SecretHash).IsUnique();
            group.HasIndex(value => value.ExpiresAt);
        });

        modelBuilder.Entity<BrowserGroupSession>(session =>
        {
            session.ToTable("BrowserGroupSessions");
            session.HasKey(value => value.SessionId);
            session.Property(value => value.SessionId).ValueGeneratedNever();
            session.HasOne<BrowserSessionGroup>().WithMany().HasForeignKey(value => value.BrowserGroupId)
                .OnDelete(DeleteBehavior.NoAction);
            session.HasOne<User>().WithMany().HasForeignKey(value => value.UserId)
                .OnDelete(DeleteBehavior.NoAction);
            session.HasIndex(value => new { value.BrowserGroupId, value.ExpiresAt });
            session.HasIndex(value => value.UserId);
        });

        modelBuilder.Entity<ActivityLog>(log =>
        {
            log.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.NoAction);
            log.Property(x => x.OccurredAt).HasConversion(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
            log.HasIndex(x => new { x.EmployeeCode, x.OccurredAt });
            log.HasIndex(x => new { x.OccurredAt, x.Id });
            log.HasIndex(x => new { x.ActivityType, x.ExpiresAt });
            log.HasIndex(x => new { x.SessionId, x.ActivityType }).IsUnique()
                .HasFilter("[SessionId] IS NOT NULL AND [ActivityType] IN ('Login Success','Logout')");
            log.HasIndex(x => x.SessionId).IsUnique()
                .HasFilter("[SessionId] IS NOT NULL AND [ActivityType] IN ('Session Expired','Session Revoked')");
            log.HasIndex(x => new { x.SessionId, x.OccurredAt });
        });

        // Sereen: Timesheet relationships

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
        // Ruaa: people are referenced by Users.EmployeeCode, like UsersRole and ServicesPermission.
        // Restrict: a user with performance records cannot be hard-deleted (and SQL Server
        // would refuse several cascade paths into one table anyway).
        modelBuilder.Entity<Objective>(entity =>
        {
            entity.Property(o => o.EmployeeCode).IsRequired().HasMaxLength(50);
            entity.Property(o => o.ReviewedByEmployeeCode).HasMaxLength(50);
            entity.HasOne(o => o.User).WithMany()
                  .HasForeignKey(o => o.EmployeeCode).HasPrincipalKey(u => u.EmployeeCode)
                  .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(o => o.ReviewedBy).WithMany()
                  .HasForeignKey(o => o.ReviewedByEmployeeCode).HasPrincipalKey(u => u.EmployeeCode)
                  .OnDelete(DeleteBehavior.Restrict);
            // a year that has objectives cannot be deleted
            entity.HasOne(o => o.PerformanceYear).WithMany()
                  .HasForeignKey(o => o.PerformanceYearId)
                  .OnDelete(DeleteBehavior.Restrict);
            entity.Property(o => o.Version).HasDefaultValue(1);
            entity.ToTable(table => table.HasCheckConstraint("CK_Objectives_Weight", "[Weight] IS NULL OR [Weight] BETWEEN 1 AND 100"));
            entity.HasIndex(o => new { o.EmployeeCode, o.PerformanceYearId, o.Version });
        });

        modelBuilder.Entity<PerformanceYear>(entity =>
        {
            entity.Property(y => y.Name).IsRequired().HasMaxLength(50);
            entity.HasIndex(y => y.Name).IsUnique();
            entity.Property(y => y.StartDate).HasColumnType("date");
            entity.Property(y => y.EndDate).HasColumnType("date");
            entity.Property(y => y.SelfAssessmentStart).HasColumnType("date");
            entity.Property(y => y.SelfAssessmentEnd).HasColumnType("date");
            entity.Property(y => y.ManagerAssessmentStart).HasColumnType("date");
            entity.Property(y => y.ManagerAssessmentEnd).HasColumnType("date");
        });

        // evaluation deadline emails: each reminder once per (year, employee, kind)
        modelBuilder.Entity<EvaluationNotice>(entity =>
        {
            entity.Property(n => n.EmployeeCode).IsRequired().HasMaxLength(50);
            entity.Property(n => n.Kind).HasConversion<string>().HasMaxLength(20);
            entity.HasIndex(n => new { n.PerformanceYearId, n.EmployeeCode, n.Kind }).IsUnique();
            entity.HasOne<PerformanceYear>().WithMany()
                  .HasForeignKey(n => n.PerformanceYearId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<HistoryEntry>(entity =>
        {
            entity.Property(h => h.EmployeeCode).IsRequired().HasMaxLength(50);
            entity.Property(h => h.ActorEmployeeCode).IsRequired().HasMaxLength(50);
            entity.HasOne(h => h.User).WithMany()
                  .HasForeignKey(h => h.EmployeeCode).HasPrincipalKey(u => u.EmployeeCode)
                  .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(h => h.Actor).WithMany()
                  .HasForeignKey(h => h.ActorEmployeeCode).HasPrincipalKey(u => u.EmployeeCode)
                  .OnDelete(DeleteBehavior.Restrict);
            // the timeline keeps every step, so an objective with history cannot be deleted
            entity.HasOne(h => h.Objective).WithMany()
                  .HasForeignKey(h => h.ObjectiveId)
                  .OnDelete(DeleteBehavior.Restrict);
        });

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

            entity.Property(u => u.PasswordHash).IsRequired(false);
            entity.Property(u => u.TokenVersion).HasDefaultValue(0);
            entity.Property(u => u.IsDeleted).HasDefaultValue(false);
            entity.ToTable("Users", table => table.HasCheckConstraint(
                "CK_Users_DeletionState",
                "([IsDeleted] = 0 AND [DeletedAt] IS NULL) OR ([IsDeleted] = 1 AND [IsActive] = 0 AND [DeletedAt] IS NOT NULL)"));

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
            entity.ToTable("Role", table => table.HasCheckConstraint(
                "CK_Role_AdminOnly", "[RoleId] = 1 AND [RoleName] COLLATE Latin1_General_100_BIN2 = N'Admin' AND DATALENGTH([RoleName]) = 10"));

            entity.HasKey(r => r.RoleId);
            entity.Property(r => r.RoleName).IsRequired().HasMaxLength(50)
                .UseCollation(PerformanceApi.Services.AccountRoles.RoleNameCollation);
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

            entity.Property(sp => sp.Service)
                .IsRequired()
                .HasMaxLength(100)
                .UseCollation("Latin1_General_100_CI_AS");

            entity.Property(sp => sp.EmployeeCode)
                .IsRequired()
                .HasMaxLength(50);

            entity.HasIndex(sp => new { sp.EmployeeCode, sp.Service })
                .IsUnique();

            // Relationship with Users
            entity.HasOne(sp => sp.User)
                .WithMany()
                .HasForeignKey(sp => sp.EmployeeCode)
                .HasPrincipalKey(u => u.EmployeeCode)
                .OnDelete(DeleteBehavior.Restrict);

            // Relationship with ServiceCatalog
            entity.HasOne<ConfiguredService>()
                .WithMany()
                .HasForeignKey(sp => sp.Service)
                .HasPrincipalKey(s => s.Name)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ConfiguredService>(entity =>
        {
            entity.ToTable("ServiceCatalog", "dbo");
            entity.HasKey(service => service.Name);
            entity.Property(service => service.IsEnabled).HasDefaultValue(true);
            entity.Property(service => service.Restricted).HasDefaultValue(false);
            entity.Property(service => service.Name).HasMaxLength(100).UseCollation("Latin1_General_100_CI_AS");
            entity.Property(service => service.DisplayName).IsRequired().HasMaxLength(100)
                .UseCollation("Latin1_General_100_CI_AS");
            entity.Property(service => service.IsDeleted).HasDefaultValue(false);
            entity.HasIndex(service => service.DisplayName).IsUnique().HasFilter("[IsDeleted] = 0");
            entity.HasQueryFilter(service => !service.IsDeleted);
        });

        // Jana: Password Setup OTP
        modelBuilder.Entity<PasswordSetupToken>(entity =>
        {
            entity.HasKey(t => t.Id);

            entity.Property(t => t.AttemptCount).HasDefaultValue(0);
            entity.Property(t => t.IsVerified).HasDefaultValue(false);

            entity.Property(t => t.OtpHash)
                  .IsRequired();

            entity.HasOne(t => t.User)
                  .WithMany()
                  .HasForeignKey(t => t.UserId)
                  .OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(t => t.UserId);
        });
    }
}
