using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using PerformanceApi.Data;
using PerformanceApi.Models;

namespace PerformanceApi.Services;

public sealed class AuditLogService(AppDbContext db, AccountRoles roles)
{
    private sealed record Actor(int Id, string Code, string Name);

    private Actor? actor;

    // 1. Identify the administrator
    public async Task IdentifyAsync(
        ClaimsPrincipal principal, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction == null ||
            principal.Identity?.IsAuthenticated != true ||
            !principal.IsInRole(AccountRoles.Admin) ||
            !int.TryParse(principal.FindFirstValue("userId"), out var id))
        {
            throw new InvalidOperationException(
                "An authenticated administrator and transaction are required.");
        }

        actor = await db.Users
            .Where(u => u.Id == id && u.IsActive && !u.IsDeleted)
            .Select(u => new Actor(u.Id, u.EmployeeCode, u.FullName))
            .SingleAsync(ct);
    }

    // 2. Start transaction and acquire lock
    public async Task<IDbContextTransaction> BeginServiceAsync(
        ClaimsPrincipal principal, CancellationToken ct)
    {
        var transaction = await db.Database.BeginTransactionAsync(ct);

        try
        {
            await db.Database.ExecuteSqlRawAsync("""
                DECLARE @result int;

                EXEC @result = sys.sp_getapplock
                    @Resource = N'PerformanceHub.AdministratorManagement',
                    @LockMode = 'Exclusive',
                    @LockOwner = 'Transaction',
                    @LockTimeout = 5000;

                IF @result < 0
                    THROW 51002, 'Service management lock unavailable.', 1;
                """, ct);

            await IdentifyAsync(principal, ct);
            return transaction;
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }

    // 3. Record changed fields
    private void Record(
        string action,
        string type,
        string id,
        string name,
        string? details,
        bool created,
        params (string Field, object? Before, object? After)[] fields)
    {
        var changes = fields
            .Where(f => created
                ? f.After != null
                : !Equals(f.Before, f.After))
            .ToArray();

        if (changes.Length == 0)
            return;

        var admin = actor ??
            throw new InvalidOperationException("Missing audit actor.");

        db.AuditLogs.Add(new AuditLog
        {
            PerformedByUserId = admin.Id,
            PerformedByEmployeeCode = admin.Code,
            PerformedByName = admin.Name,

            EntityType = type,
            EntityId = id,
            EntityName = name,

            Details = details,
            Action = action,
            OccurredAt = DateTime.UtcNow,

            OldValues = created ? null : JsonSerializer.Serialize(
                changes.ToDictionary(f => f.Field, f => f.Before)),

            NewValues = JsonSerializer.Serialize(
                changes.ToDictionary(f => f.Field, f => f.After))
        });
    }

    // 4. Snapshot models
    public sealed record DepartmentInfo(int Id, string Name);

    public sealed record ManagerInfo(string? Code, string? Name);

    public sealed record Employee(
        int Id, string Code, string Name,
        string DisplayName, string Position, string Email,
        DepartmentInfo Department, ManagerInfo Manager,
        bool Active, bool Deleted, string? Role);

    // Read employee snapshots
    public Task<Dictionary<int, Employee>> EmployeesAsync(
        int id, bool includeReports, CancellationToken ct)
    {
        return db.Users.AsNoTracking()
            .Where(u => u.Id == id ||
                (includeReports && !u.IsDeleted &&
                 db.Users.Any(m =>
                    m.Id == id &&
                    m.EmployeeCode == u.ManagerCode)))

            .Select(u => new Employee(
                u.Id, u.EmployeeCode, u.FullName,
                u.DisplayName, u.Position, u.Email,

                new DepartmentInfo(u.DepartmentId, u.Department!.Name),
                new ManagerInfo(u.ManagerCode, u.ManagerName),

                u.IsActive, u.IsDeleted,

                db.UsersRoles.Any(r =>
                    r.EmployeeCode == u.EmployeeCode &&
                    r.RoleId == AccountRoles.AdminRoleId)
                    ? AccountRoles.Admin : null))

            .ToDictionaryAsync(u => u.Id, ct);
    }

    // 5. Employee changes
    public void EmployeeChanges(Employee? old, Employee current)
    {
        void Log(string action, params (string, object?, object?)[] fields)
        {
            Record(action, "Employee",
                current.Id.ToString(), current.Name,
                current.Code, old == null, fields);
        }

        if (old == null)
        {
            Log("Employee Created",
                ("EmployeeCode", null, current.Code),
                ("FullName", null, current.Name),
                ("DisplayName", null, current.DisplayName),
                ("Position", null, current.Position),
                ("Department", null, current.Department),
                ("Manager", null,
                    current.Manager.Code == null ? null : current.Manager),
                ("IsActive", null, current.Active),
                ("IsDeleted", null, current.Deleted));
        }
        else
        {
            Log("Employee Updated",
                ("FullName", old.Name, current.Name),
                ("EmployeeCode", old.Code, current.Code),
                ("DisplayName", old.DisplayName, current.DisplayName),
                ("Position", old.Position, current.Position),
                ("Email", old.Email, current.Email));

            Log("Manager Changed",
                ("Manager", old.Manager, current.Manager));

            Log("Department Changed",
                ("Department", old.Department, current.Department));

            if (current.Deleted && !old.Deleted)
            {
                Log("Employee Deleted",
                    ("IsDeleted", old.Deleted, current.Deleted),
                    ("IsActive", old.Active, current.Active));
            }
            else
            {
                Log(current.Active
                    ? "Employee Activated" : "Employee Deactivated",
                    ("IsActive", old.Active, current.Active));
            }
        }

        Log(current.Role == null ? "Role Removed" : "Role Assigned",
            ("Role", old?.Role, current.Role));
    }

    // 6. Department changes
    public async Task DepartmentAsync(
        int id, string? previous, CancellationToken ct)
    {
        var name = await db.Departments
            .Where(d => d.Id == id)
            .Select(d => d.Name)
            .SingleAsync(ct);

        Record(
            previous == null ? "Department Created" : "Department Updated",
            "Department", id.ToString(), name,
            null, previous == null,
            ("Name", previous, name));

        await db.SaveChangesAsync(ct);
    }

    // 7. Service changes
    public async Task SaveServiceAsync(
        ConfiguredService service, CancellationToken ct)
    {
        // Get original values before saving
        var entry = db.Entry(service);

        var old = entry.State == EntityState.Added
            ? null
            : (ConfiguredService)entry.OriginalValues.ToObject();

        await db.SaveChangesAsync(ct);

        // Get updated values from the database
        var row = await db.ConfiguredServices
            .IgnoreQueryFilters()
            .AsNoTracking()
            .SingleAsync(s => s.Name == service.Name, ct);

        void Log(string action, params (string, object?, object?)[] fields)
        {
            Record(action, "Service", row.Name,
                row.DisplayName, null, old == null, fields);
        }

        if (old == null)
        {
            Log("Service Created",
                ("Name", null, row.Name),
                ("DisplayName", null, row.DisplayName),
                ("Restricted", null, row.Restricted),
                ("IsEnabled", null, row.IsEnabled),
                ("IsDeleted", null, row.IsDeleted));
        }
        else
        {
            // Rename service
            Log("Service Renamed",
                ("DisplayName", old.DisplayName, row.DisplayName));

            // Delete or restore service
            Log(row.IsDeleted ? "Service Deleted" : "Service Restored",
                ("IsDeleted", old.IsDeleted, row.IsDeleted));

            // Change service restriction
            Log(row.Restricted
                ? "Service Restricted" : "Service Unrestricted",
                ("Restricted", old.Restricted, row.Restricted));

            // Enable or disable service
            Log(row.IsEnabled ? "Service Enabled" : "Service Disabled",
                ("IsEnabled", old.IsEnabled, row.IsEnabled));
        }

        await db.SaveChangesAsync(ct);
    }

    // 8. Read employee selection
    public Task<bool> SelectionAsync(
        string code, string service, CancellationToken ct)
    {
        return roles.IsSelectedAsync(code, service, ct);
    }

    // 9. Permission changes
    public async Task PermissionAsync(
        User employee, string service, bool before, CancellationToken ct)
    {
        var selected = await roles.IsSelectedAsync(
            employee.EmployeeCode, service, ct);

        var row = await db.ConfiguredServices.AsNoTracking()
            .SingleAsync(s => s.Name == service, ct);

        bool Access(bool selection) =>
            employee.IsActive &&
            !employee.IsDeleted &&
            row.IsEnabled &&
            (!row.Restricted || selection);

        Record(
            selected ? "Employee Access Granted" : "Employee Access Revoked",
            "Service", row.Name, row.DisplayName,
            $"{employee.EmployeeCode} — {employee.FullName}",
            false,
            ("IsSelected", before, selected),
            ("HasAccess", Access(before), Access(selected)));

        await db.SaveChangesAsync(ct);
    }
}