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
    private readonly AppDbContext _db;
    private readonly AccountRoles _roles;
    private static readonly string[] BuiltInServices = ["Performance", "Timesheet"];
    private const string CatalogUnavailable = "The service catalog has not been provisioned.";

    public AdminServicePermissionsController(AppDbContext db, AccountRoles roles)
    {
        _db = db;
        _roles = roles;
    }

    [HttpGet]
    public async Task<IActionResult> List(CancellationToken cancellationToken)
    {
        var configured = await ReadCatalogAsync(cancellationToken);
        var services = BuiltInServices.Concat(configured ?? []).ToArray();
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
            var allowedServices = services.Where(service => BuiltInServices.Contains(service)
                ? overrides[service].FirstOrDefault()?.IsAllowed ?? true
                : overrides[service].Any(permission => permission.IsAllowed)).ToArray();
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
            .FirstOrDefaultAsync(u => u.EmployeeCode == employeeCode && !u.IsDeleted);

        if (user == null)
            return NotFound("Employee not found");

        return Ok(new
        {
            employeeCode = user.EmployeeCode,
            performance = await _roles.CanSubmitAsync(user.EmployeeCode, "Performance"),
            timesheet = await _roles.CanSubmitAsync(user.EmployeeCode, "Timesheet")
        });
    }

    [HttpPut("{employeeCode}")]
    public async Task<IActionResult> UpdatePermission(
        string employeeCode,
        UpdateServicePermissionDto dto)
    {
        var user = await _db.Users
            .FirstOrDefaultAsync(u => u.EmployeeCode == employeeCode && !u.IsDeleted);

        if (user == null)
            return NotFound("Employee not found");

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

            return await UpdateCustomPermissionAsync(user.EmployeeCode, service, dto.IsAllowed!.Value,
                HttpContext.RequestAborted);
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

    private async Task<IActionResult> UpdateCustomPermissionAsync(
        string employeeCode, string service, bool isAllowed, CancellationToken cancellationToken)
    {
        await using var transaction = await _db.Database.BeginTransactionAsync(cancellationToken);
        // Serialize custom permission writes so concurrent grants cannot both insert the same pair.
        await _db.Database.ExecuteSqlRawAsync(
            "DECLARE @result int; EXEC @result = sys.sp_getapplock " +
            "@Resource = N'PerformanceHub.CustomServicePermissions', @LockMode = 'Exclusive', " +
            "@LockOwner = 'Transaction', @LockTimeout = 5000; " +
            "IF @result < 0 THROW 51002, 'Custom service permission lock unavailable.', 1;",
            cancellationToken);

        var matching = _db.ServicesPermissions.Where(permission =>
            permission.EmployeeCode == employeeCode &&
            permission.Service != "Performance" && permission.Service != "Timesheet" &&
            EF.Functions.Collate(permission.Service, "Latin1_General_100_CI_AS") == service);

        if (isAllowed)
        {
            var permission = await matching.OrderByDescending(row => row.IsAllowed)
                .ThenBy(row => row.Id).FirstOrDefaultAsync(cancellationToken);
            if (permission == null)
                _db.ServicesPermissions.Add(new ServicesPermission { EmployeeCode = employeeCode, Service = service, IsAllowed = true });
            else
                permission.IsAllowed = true;

            await _db.SaveChangesAsync(cancellationToken);
        }
        else
        {
            await matching.ExecuteDeleteAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return Ok(new { employeeCode, service, isAllowed });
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
}
