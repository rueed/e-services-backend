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
[Authorize(Roles = AccountRoles.ServiceManagementRoles)]
public class AdminServicePermissionsController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly AccountRoles _roles;
    private static readonly string[] BuiltInServices = ["Performance", "Timesheet"];
    private const string CatalogRoles = AccountRoles.SuperAdmin + "," + AccountRoles.ServicesAdmin;
    private const string CatalogUnavailable = "The service catalog has not been provisioned.";

    public AdminServicePermissionsController(AppDbContext db, AccountRoles roles)
    {
        _db = db;
        _roles = roles;
    }

    [HttpGet]
    [Authorize(Roles = CatalogRoles)]
    public async Task<IActionResult> List(CancellationToken cancellationToken)
    {
        var configured = await ReadCatalogAsync(cancellationToken);
        var services = BuiltInServices.Concat(configured ?? []).ToArray();
        var assignments = _roles.Administrators;
        var employees = await _db.Users
            .Where(user => !assignments.Any(link => link.EmployeeCode == user.EmployeeCode))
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
            var overrides = employee.permissions.ToDictionary(
                permission => permission.Service, permission => permission.IsAllowed, StringComparer.OrdinalIgnoreCase);
            var allowedServices = services.Where(service =>
                overrides.TryGetValue(service, out var allowed) ? allowed : BuiltInServices.Contains(service)).ToArray();
            return new
            {
                employee.EmployeeCode, employee.FullName, employee.Position, employee.IsActive,
                performance = allowedServices.Contains("Performance"),
                timesheet = allowedServices.Contains("Timesheet"),
                allowedServices
            };
        });

        return Ok(new { services, configuredServices = configured ?? [], catalogReady = configured != null, employees = directory });
    }

    [HttpPost]
    [Authorize(Roles = CatalogRoles)]
    public async Task<IActionResult> CreateService(CreateServiceDto dto, CancellationToken cancellationToken)
    {
        var name = dto.Name.Trim();
        if (name.Length == 0)
            return BadRequest(new { message = "Enter a service name." });

        if (BuiltInServices.Contains(name, StringComparer.OrdinalIgnoreCase))
            return Conflict(new { message = "A service with this name already exists." });

        // A previously unsupported permission key must not grant access to a new service.
        if (await _db.ServicesPermissions.AnyAsync(permission => permission.Service == name, cancellationToken))
            return Conflict(new { message = "This name is already used by existing permission records." });

        _db.ConfiguredServices.Add(new ConfiguredService { Name = name });
        try
        {
            await _db.SaveChangesAsync(cancellationToken);
            return StatusCode(StatusCodes.Status201Created, new { name, isOperational = false });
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
            .FirstOrDefaultAsync(u => u.EmployeeCode == employeeCode);

        if (user == null)
            return NotFound("Employee not found");

        if (User.IsInRole(AccountRoles.ServicesAdmin) &&
            await _roles.Administrators.AnyAsync(link => link.EmployeeCode == user.EmployeeCode))
            return Forbid();

        var permissions = await _db.ServicesPermissions
            .Where(p => p.EmployeeCode == employeeCode)
            .ToListAsync();

        return Ok(new
        {
            employeeCode = user.EmployeeCode,
            performance = permissions
                .FirstOrDefault(p => p.Service == "Performance")?.IsAllowed ?? true,
            timesheet = permissions
                .FirstOrDefault(p => p.Service == "Timesheet")?.IsAllowed ?? true
        });
    }

    [HttpPut("{employeeCode}")]
    public async Task<IActionResult> UpdatePermission(
        string employeeCode,
        UpdateServicePermissionDto dto)
    {
        var user = await _db.Users
            .FirstOrDefaultAsync(u => u.EmployeeCode == employeeCode);

        if (user == null)
            return NotFound("Employee not found");

        if (!User.IsInRole(AccountRoles.SuperAdmin) &&
            await _roles.Administrators.AnyAsync(link => link.EmployeeCode == user.EmployeeCode))
            return Forbid();

        var requestedName = dto.Service.Trim();
        var service = BuiltInServices.FirstOrDefault(name => name.Equals(requestedName, StringComparison.OrdinalIgnoreCase));
        if (service == null)
        {
            if (!User.IsInRole(AccountRoles.SuperAdmin) && !User.IsInRole(AccountRoles.ServicesAdmin))
                return Forbid();

            var configured = await ReadCatalogAsync(HttpContext.RequestAborted);
            if (configured == null)
                return Conflict(new { message = CatalogUnavailable });

            service = configured.FirstOrDefault(name => name.Equals(requestedName, StringComparison.OrdinalIgnoreCase));
            if (service == null)
                return BadRequest("Invalid service");
        }

        var permission = await _db.ServicesPermissions
            .FirstOrDefaultAsync(p =>
                p.EmployeeCode == employeeCode &&
                p.Service == service);

        if (permission == null)
        {
            permission = new ServicesPermission
            {
                EmployeeCode = employeeCode,
                Service = service,
                IsAllowed = dto.IsAllowed!.Value
            };

            _db.ServicesPermissions.Add(permission);
        }
        else
        {
            permission.IsAllowed = dto.IsAllowed!.Value;
        }

        await _db.SaveChangesAsync();

        return Ok(new
        {
            employeeCode,
            service,
            isAllowed = permission.IsAllowed
        });
    }

    private async Task<string[]?> ReadCatalogAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await _db.ConfiguredServices.OrderBy(service => service.Name)
                .Select(service => service.Name).ToArrayAsync(cancellationToken);
        }
        catch (SqlException exception) when (exception.Number == 208)
        {
            return null;
        }
    }
}
