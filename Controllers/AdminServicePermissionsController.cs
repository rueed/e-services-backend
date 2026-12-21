using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using PerformanceApi.Data;
using PerformanceApi.Dtos;
using PerformanceApi.Models;
using PerformanceApi.Services;

namespace PerformanceApi.Controllers;

[ApiController]
[Route("api/admin/service-permissions")]
[Authorize(Roles = AccountRoles.Admin)]
public class AdminServicePermissionsController : ControllerBase
{
    private readonly AuditLogService _audit;
    private readonly AppDbContext _db;
    private readonly ActivityLogService _activity;
    private static readonly string[] BuiltInServices = ["Performance", "Timesheet"];
    private const string CatalogUnavailable = "The service catalog has not been provisioned.";

    public AdminServicePermissionsController(AppDbContext db, ActivityLogService activity, AuditLogService audit)
    {
        _audit = audit;
        _db = db;
        _activity = activity;
    }

    [HttpGet]
    public async Task<IActionResult> List(CancellationToken cancellationToken)
    {
        var configured = await ReadCatalogAsync(cancellationToken);
        var catalog = await _db.ConfiguredServices.AsNoTracking().OrderBy(service => service.Name)
            .Select(service => new { serviceId = service.Name, service.Name, service.IsEnabled, service.Restricted,
                service.DisplayName,
                selectedEmployeeCount = _db.EligibleSelections.Count(p =>
                    EF.Functions.Collate(p.Service, AccountRoles.RoleNameCollation) == service.Name) })
            .ToListAsync(cancellationToken);
        var employees = await _db.Users
            .Where(user => !user.IsDeleted)
            .OrderBy(user => user.FullName).ThenBy(user => user.Id)
            .Select(user => new
            {
                user.EmployeeCode,
                user.FullName,
                user.Position,
                user.IsActive,
                permissions = _db.ServicesPermissions.Where(permission => permission.EmployeeCode == user.EmployeeCode)
                    .Select(permission => new { permission.Service, permission.IsAllowed }).ToList()
            })
            .ToListAsync(cancellationToken);

        var directory = employees.Select(employee =>
        {
            var overrides = employee.permissions.ToLookup(permission => permission.Service, StringComparer.OrdinalIgnoreCase);
            var serviceAccess = catalog.Select(service => new { serviceId = service.serviceId, service.Name,
                service.DisplayName,
                service.Restricted, isSelected = overrides[service.Name].Any(permission => permission.IsAllowed),
                hasAccess = employee.IsActive && service.IsEnabled && (!service.Restricted ||
                    overrides[service.Name].Any(permission => permission.IsAllowed)) }).ToArray();
            var allowedServices = serviceAccess.Where(service => service.hasAccess).Select(service => service.Name).ToArray();
            return new
            {
                employee.EmployeeCode, employee.FullName, employee.Position, employee.IsActive,
                performance = allowedServices.Contains("Performance"),
                timesheet = allowedServices.Contains("Timesheet"),
                allowedServices, services = serviceAccess
            };
        });

        return Ok(new { services = catalog, configuredServices = configured ?? [], catalogReady = configured != null, employees = directory });
    }

    [HttpPost]
    public async Task<IActionResult> CreateService(CreateServiceDto dto, CancellationToken cancellationToken)
    {
        var name = dto.Name.Trim();
        if (!IsValidName(name))
            return BadRequest(new { message = "Enter a valid service name." });

        if (BuiltInServices.Contains(name, StringComparer.OrdinalIgnoreCase))
            return Conflict(new { message = "A service with this name already exists." });

        await using var transaction = await _audit.BeginServiceAsync(User, cancellationToken);
        if (await _db.ConfiguredServices.IgnoreQueryFilters().AnyAsync(service => service.Name == name, cancellationToken) ||
            await _db.ConfiguredServices.AnyAsync(service =>
                EF.Functions.Collate(service.DisplayName, "Latin1_General_100_CI_AS") == name, cancellationToken))
            return Conflict(new { message = "A service with this name already exists." });

        // A previously unsupported permission key must not grant access to a new service.
        if (await _db.ServicesPermissions.AnyAsync(permission => permission.Service == name, cancellationToken))
            return Conflict(new { message = "This name is already used by existing permission records." });

        var service = new ConfiguredService
        {
            Name = name, DisplayName = name, IsEnabled = true, Restricted = false, IsDeleted = false
        };
        _db.ConfiguredServices.Add(service);
        try
        {
            await _audit.SaveServiceAsync(service, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return StatusCode(StatusCodes.Status201Created, new { serviceId = name, name, service.DisplayName, service.IsEnabled,
                service.Restricted, service.IsDeleted, selectedEmployeeCount = 0 });
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            return Conflict(new { message = "A service with this name already exists." });
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 208 })
        {
            return Conflict(new { message = CatalogUnavailable });
        }
    }

    [HttpGet("{employeeCode}")]
    public async Task<IActionResult> GetPermissions(string employeeCode)
    {
        var user = await _db.Users
            .FirstOrDefaultAsync(u => u.EmployeeCode == employeeCode && !u.IsDeleted);

        if (user == null)
            return NotFound("Employee not found");

        var serviceStates = await _db.ConfiguredServices.AsNoTracking().Where(service =>
                service.Name == "Performance" || service.Name == "Timesheet")
            .Select(service => new { serviceId = service.Name, service.Name, service.Restricted,
                isSelected = _db.ServicesPermissions.Any(permission => permission.EmployeeCode == user.EmployeeCode &&
                    permission.IsAllowed && EF.Functions.Collate(permission.Service, "Latin1_General_100_CI_AS") == service.Name),
                selectedEmployeeCount = _db.EligibleSelections.Count(p =>
                    EF.Functions.Collate(p.Service, AccountRoles.RoleNameCollation) == service.Name),
                hasAccess = user.IsActive && !user.IsDeleted && service.IsEnabled && (!service.Restricted || _db.ServicesPermissions.Any(permission =>
                    permission.EmployeeCode == user.EmployeeCode && permission.IsAllowed &&
                    EF.Functions.Collate(permission.Service, "Latin1_General_100_CI_AS") == service.Name)) })
            .ToListAsync();
        return Ok(new
        {
            employeeCode = user.EmployeeCode,
            performance = serviceStates.FirstOrDefault(s => s.Name == "Performance")?.hasAccess ?? false,
            timesheet = serviceStates.FirstOrDefault(s => s.Name == "Timesheet")?.hasAccess ?? false,
            services = serviceStates
        });
    }

    [HttpPut("{employeeCode}")]
    public async Task<IActionResult> UpdatePermission(
        string employeeCode,
        UpdateServicePermissionDto dto)
    {
        await using var transaction = await _audit.BeginServiceAsync(User, HttpContext.RequestAborted);
        var user = await _db.Users
            .FirstOrDefaultAsync(u => u.EmployeeCode == employeeCode && !u.IsDeleted);

        if (user == null)
            return NotFound("Employee not found");

        var administrator = await CurrentAdministratorAsync(HttpContext.RequestAborted);
        if (administrator == null) return Unauthorized();

        var requestedName = dto.Service.Trim();
        var service = BuiltInServices.FirstOrDefault(name => name.Equals(requestedName, StringComparison.OrdinalIgnoreCase));
        if (service == null)
        {
            var configured = await ReadCatalogAsync(HttpContext.RequestAborted);
            if (configured == null)
                return Conflict(new { message = CatalogUnavailable });

            service = configured.FirstOrDefault(name => name.Equals(requestedName, StringComparison.OrdinalIgnoreCase));
            if (service == null)
                return BadRequest("Invalid service");

            return await UpdateCustomPermissionAsync(transaction, administrator, user, service, dto.IsAllowed!.Value,
                HttpContext.RequestAborted);
        }

        var permission = await _db.ServicesPermissions
            .FirstOrDefaultAsync(p =>
                p.EmployeeCode == employeeCode &&
                p.Service == service);

        var isSelected = permission?.IsAllowed == true;
        var desiredSelection = dto.IsAllowed!.Value;
        if (isSelected != desiredSelection)
        {
            if (permission == null)
            {
                permission = new ServicesPermission
                {
                    EmployeeCode = employeeCode,
                    Service = service,
                    IsAllowed = true
                };

                _db.ServicesPermissions.Add(permission);
            }
            else
            {
                permission.IsAllowed = desiredSelection;
            }

            var before = await _audit.SelectionAsync(user.EmployeeCode, service, HttpContext.RequestAborted);
            await _db.SaveChangesAsync();
            await _audit.PermissionAsync(user, service, before, HttpContext.RequestAborted);
            await transaction.CommitAsync(HttpContext.RequestAborted);
            await _activity.ServicePermissionChangedAsync(administrator, ActivityLogService.SessionId(User), service,
                desiredSelection ? "Employee selected" : "Employee unselected", employeeCode);
        }

        var selectedCount = await _db.EligibleSelections.CountAsync(p =>
            EF.Functions.Collate(p.Service, AccountRoles.RoleNameCollation) == service);
        var restricted = await _db.ConfiguredServices.Where(s => s.Name == service).Select(s => s.Restricted).SingleAsync();
        var operational = await _db.ConfiguredServices.Where(s => s.Name == service).Select(s => s.IsEnabled).SingleAsync();
        return Ok(new
        {
            employeeCode,
            service,
            serviceId = service,
            isAllowed = desiredSelection,
            isSelected = desiredSelection,
            restricted,
            hasAccess = user.IsActive && !user.IsDeleted && operational && (!restricted || desiredSelection),
            selectedEmployeeCount = selectedCount
        });
    }

    private async Task<IActionResult> UpdateCustomPermissionAsync(
        Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction transaction,
        User administrator, User user, string service, bool isAllowed, CancellationToken cancellationToken)
    {
        var employeeCode = user.EmployeeCode;
        var matching = _db.ServicesPermissions.Where(permission =>
            permission.EmployeeCode == employeeCode &&
            permission.Service != "Performance" && permission.Service != "Timesheet" &&
            EF.Functions.Collate(permission.Service, "Latin1_General_100_CI_AS") == service);

        var wasSelected = await matching.AnyAsync(row => row.IsAllowed, cancellationToken);
        if (wasSelected != isAllowed && isAllowed)
        {
            var permission = await matching.OrderByDescending(row => row.IsAllowed)
                .ThenBy(row => row.Id).FirstOrDefaultAsync(cancellationToken);
            if (permission == null)
                _db.ServicesPermissions.Add(new ServicesPermission { EmployeeCode = employeeCode, Service = service, IsAllowed = true });
            else
                permission.IsAllowed = true;

            await _db.SaveChangesAsync(cancellationToken);
        }
        else if (wasSelected != isAllowed)
        {
            await matching.ExecuteDeleteAsync(cancellationToken);
        }

        await _audit.PermissionAsync(user, service, wasSelected, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        if (wasSelected != isAllowed)
            await _activity.ServicePermissionChangedAsync(administrator, ActivityLogService.SessionId(User), service,
                isAllowed ? "Employee selected" : "Employee unselected", employeeCode);
        var restricted = await _db.ConfiguredServices.Where(s => s.Name == service).Select(s => s.Restricted).SingleAsync(cancellationToken);
        var operational = await _db.ConfiguredServices.Where(s => s.Name == service).Select(s => s.IsEnabled).SingleAsync(cancellationToken);
        var selectedCount = await _db.EligibleSelections.CountAsync(p =>
            EF.Functions.Collate(p.Service, AccountRoles.RoleNameCollation) == service, cancellationToken);
        return Ok(new { employeeCode, serviceId = service, service, isAllowed, isSelected = isAllowed,
            restricted, hasAccess = user.IsActive && !user.IsDeleted && operational && (!restricted || isAllowed),
            selectedEmployeeCount = selectedCount });
    }

    private async Task<User?> CurrentAdministratorAsync(CancellationToken cancellationToken)
    {
        if (!int.TryParse(User.FindFirst("userId")?.Value, out var administratorId)) return null;
        return await _db.Users.AsNoTracking().SingleOrDefaultAsync(user =>
            user.Id == administratorId && user.IsActive && !user.IsDeleted, cancellationToken);
    }

    private async Task<string[]?> ReadCatalogAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await _db.ConfiguredServices.Where(service => service.Name != "Performance" && service.Name != "Timesheet")
                .OrderBy(service => service.Name)
                .Select(service => service.Name).ToArrayAsync(cancellationToken);
        }
        catch (SqlException exception) when (exception.Number == 208)
        {
            return null;
        }
    }

    private static bool IsValidName(string name) => name.Length is > 0 and <= 100 &&
        name[0] != ' ' && name[^1] != ' ' && !name.Any(char.IsControl) &&
        name.All(character => char.IsLetterOrDigit(character) || character is ' ' or '.' or '&' or '(' or ')' or '_' or '-');
}
