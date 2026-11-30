using Microsoft.EntityFrameworkCore;
using PerformanceApi.Models;

namespace PerformanceApi.Data;

public class AppDbContext : DbContext
{

    // The constructor receives the options (database provider, connection string...)
    // from Program.cs and passes them to the base DbContext.
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }

<<<<<<< HEAD
    // Ruaa: Objectives and Evaluations
    public DbSet<Objective> Objectives { get; set; }
    public DbSet<Evaluation> Evaluations { get; set; }

    // Jana: Users and Departments
=======
>>>>>>> jana-authlog
    public DbSet<User> Users => Set<User>();
    public DbSet<Department> Departments => Set<Department>();
    public DbSet<RoleEntity> Roles => Set<RoleEntity>();
    public DbSet<UsersRole> UsersRoles => Set<UsersRole>();
    public DbSet<ServicesPermission> ServicesPermissions => Set<ServicesPermission>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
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
using Microsoft.EntityFrameworkCore;
using PerformanceApi.Models;

namespace PerformanceApi.Data;

public class AppDbContext : DbContext
{

    // The constructor receives the options (database provider, connection string...)
    // from Program.cs and passes them to the base DbContext.
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }

<<<<<<< HEAD
    // Ruaa: Objectives and Evaluations
    public DbSet<Objective> Objectives { get; set; }
    public DbSet<Evaluation> Evaluations { get; set; }

    // Jana: Users and Departments
=======
>>>>>>> jana-authlog
    public DbSet<User> Users => Set<User>();
    public DbSet<Department> Departments => Set<Department>();
    public DbSet<RoleEntity> Roles => Set<RoleEntity>();
    public DbSet<UsersRole> UsersRoles => Set<UsersRole>();
    public DbSet<ServicesPermission> ServicesPermissions => Set<ServicesPermission>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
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