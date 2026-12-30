using PerformanceApi.DTOs.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PerformanceApi.Data;
using PerformanceApi.Models;
using PerformanceApi.Services;

namespace PerformanceApi.Controllers;

[ApiController]
[Route("api/admin/services")]
[Authorize(Roles = AccountRoles.Admin)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AdminServicesController(
    AppDbContext db,
   
    AuditLogService audit) : ControllerBase
{
  


    // 1. Get all services
    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct)
    {
        var services = await db.ConfiguredServices
            .OrderBy(s => s.Name)
            .Select(s => new
            {
                serviceId = s.Name,
                s.Name,
                s.DisplayName,
                s.IsEnabled,
                s.Restricted,

                selectedEmployeeCount = db.EligibleSelections.Count(p =>
                    EF.Functions.Collate(
                        p.Service, AccountRoles.RoleNameCollation) == s.Name)
            })
            .ToListAsync(ct);

        return Ok(new { services });
    }


    // 2. Enable or disable a service
    [HttpPut("availability")]
    public async Task<IActionResult> Update(
        AvailabilityRequest request, CancellationToken ct)
    {
        await using var transaction = await audit.BeginServiceAsync(User, ct);

        var service = await FindServiceAsync(request.ServiceName.Trim(), ct);

        if (service == null)
            return ServiceNotFound();

        service.IsEnabled = request.IsEnabled!.Value;

        await audit.SaveServiceAsync(service, ct);
        await transaction.CommitAsync(ct);

        return Ok(new
        {
            serviceId = service.Name,
            service.Name,
            service.DisplayName,
            service.IsEnabled,
            service.Restricted,
            selectedEmployeeCount = await CountSelectedAsync(service.Name, ct)
        });
    }


    // 3. Restricted or unrestricted access
    [HttpPut("restriction")]
    public async Task<IActionResult> UpdateRestriction(
        RestrictionRequest request, CancellationToken ct)
    {
        await using var transaction = await audit.BeginServiceAsync(User, ct);

        var service = await FindServiceAsync(request.ServiceName.Trim(), ct);

        if (service == null)
            return ServiceNotFound();

        bool restricted = request.Restricted!.Value;

        if (service.Restricted != restricted)
        {
            var admin = await CurrentAdministratorAsync(ct);

            if (admin == null)
                return Unauthorized();

            service.Restricted = restricted;

            await audit.SaveServiceAsync(service, ct);
            await transaction.CommitAsync(ct);

          
        }

        return Ok(new
        {
            serviceId = service.Name,
            service.Name,
            service.DisplayName,
            service.Restricted,
            selectedEmployeeCount = await CountSelectedAsync(service.Name, ct)
        });
    }


    // 4. Rename a service
    [HttpPut("{serviceId}/name")]
    public async Task<IActionResult> Rename(
        string serviceId, RenameRequest request, CancellationToken ct)
    {
        string displayName = request.DisplayName.Trim();

        if (!IsValidName(displayName))
            return BadRequest(new
            {
                message = "Service names may contain letters, numbers, spaces, periods, ampersands, parentheses, underscores, and hyphens."
            });

        await using var transaction = await audit.BeginServiceAsync(User, ct);

        var service = await FindServiceAsync(serviceId, ct);

        if (service == null)
            return ServiceNotFound();

        if (service.DisplayName == displayName)
            return Ok(ServiceDetails(service));

        bool nameExists = await db.ConfiguredServices.AnyAsync(s =>
            s.Name != service.Name &&
            EF.Functions.Collate(
                s.DisplayName, "Latin1_General_100_CI_AS") == displayName, ct);

        if (nameExists)
            return DuplicateName();

        var admin = await CurrentAdministratorAsync(ct);

        if (admin == null)
            return Unauthorized();

       
        service.DisplayName = displayName;

        try
        {
            await audit.SaveServiceAsync(service, ct);
            await transaction.CommitAsync(ct);
        }
        catch (DbUpdateException ex) when (
            ex.InnerException is Microsoft.Data.SqlClient.SqlException
            { Number: 2601 or 2627 })
        {
            return DuplicateName();
        }

        

        return Ok(ServiceDetails(service));
    }


    // 5. Soft delete any service
    [HttpDelete("{serviceId}")]
    public async Task<IActionResult> Delete(
        string serviceId, CancellationToken ct)
    {
        await using var transaction = await audit.BeginServiceAsync(User, ct); // Start a transaction for auditing purposes

        var service = await FindServiceAsync(serviceId, ct);
        var admin = await CurrentAdministratorAsync(ct);

        if (service == null)
            return ServiceNotFound();

        if (admin == null)
            return Unauthorized();

        service.IsDeleted = true;

        await audit.SaveServiceAsync(service, ct);
        await transaction.CommitAsync(ct);

        

        return NoContent();
    }

    [HttpGet("deleted")]
    public async Task<IActionResult> DeletedServices(CancellationToken ct)
    {
        var services = await db.ConfiguredServices
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(s => s.IsDeleted)
            .OrderBy(s => s.DisplayName)
            .Select(s => new
            {
                serviceId = s.Name,
                s.Name,
                s.DisplayName,
                s.IsEnabled,
                s.Restricted
            })
            .ToListAsync(ct);

        return Ok(new { services });
    }
    [HttpPut("{serviceId}/restore")]
    public async Task<IActionResult> Restore(
    string serviceId, CancellationToken ct)
    {
        await using var transaction = await audit.BeginServiceAsync(User, ct);

        var service = await db.ConfiguredServices
            .IgnoreQueryFilters()
            .SingleOrDefaultAsync(s => s.Name == serviceId && s.IsDeleted, ct);

        if (service == null)
            return ServiceNotFound();

        bool nameExists = await db.ConfiguredServices.AnyAsync(s =>
            s.Name != service.Name &&
            !s.IsDeleted &&
            EF.Functions.Collate(
                s.DisplayName, "Latin1_General_100_CI_AS") == service.DisplayName, ct);

        if (nameExists)
            return DuplicateName();

        // Restore service
        service.IsDeleted = false;

        try
        {
            await audit.SaveServiceAsync(service, ct);
            await transaction.CommitAsync(ct);
        }
        catch (DbUpdateException ex) when (
            ex.InnerException is Microsoft.Data.SqlClient.SqlException
            { Number: 2601 or 2627 })
        {
            return DuplicateName();
        }

        return Ok(ServiceDetails(service));
    }

    // ---------------- Helper Functions ----------------

    private Task<ConfiguredService?> FindServiceAsync(
        string name, CancellationToken ct)
    {
        return db.ConfiguredServices
            .SingleOrDefaultAsync(s => s.Name == name, ct);
    }

    private Task<int> CountSelectedAsync(
        string name, CancellationToken ct)
    {
        return db.EligibleSelections.CountAsync(p =>
            EF.Functions.Collate(
                p.Service, AccountRoles.RoleNameCollation) == name, ct);
    }

    private async Task<User?> CurrentAdministratorAsync(CancellationToken ct)
    {
        if (!int.TryParse(User.FindFirst("userId")?.Value, out var id))
            return null;

        return await db.Users.AsNoTracking().SingleOrDefaultAsync(u =>
            u.Id == id && u.IsActive && !u.IsDeleted, ct);
    }

    private static object ServiceDetails(ConfiguredService s) => new
    {
        serviceId = s.Name,
        s.Name,
        s.DisplayName,
        s.IsEnabled,
        s.Restricted
    };

    private IActionResult ServiceNotFound() =>
        NotFound(new { message = "Service not found." });

    private IActionResult DuplicateName() =>
        Conflict(new { message = "A service with this name already exists." });

    private static bool IsValidName(string name) =>
        name.Length is > 0 and <= 100 &&
        name[0] != ' ' &&
        name[^1] != ' ' &&
        !name.Any(char.IsControl) &&
        name.All(c => char.IsLetterOrDigit(c) || " .&()_-".Contains(c));
}