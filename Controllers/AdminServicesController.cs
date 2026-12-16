using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PerformanceApi.Data;
using PerformanceApi.Services;

namespace PerformanceApi.Controllers;

[ApiController]
[Route("api/admin/services")]
[Authorize(Roles = AccountRoles.Admin)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AdminServicesController(AppDbContext db) : ControllerBase
{
    public record AvailabilityRequest([Required, MaxLength(100)] string ServiceName, [Required] bool? IsEnabled);

    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct)
    {
        var services = await db.ConfiguredServices.OrderBy(s => s.Name)
            .Select(s => new { s.Name, s.IsEnabled }).ToListAsync(ct);
        return Ok(new { services });
    }

    [HttpPut("availability")]
    public async Task<IActionResult> Update(AvailabilityRequest request, CancellationToken ct)
    {
        var name = request.ServiceName.Trim();
        var service = await db.ConfiguredServices.SingleOrDefaultAsync(s => s.Name == name, ct);
        if (service == null) return NotFound(new { message = "Service not found." });

        service.IsEnabled = request.IsEnabled!.Value;
        await db.SaveChangesAsync(ct);
        return Ok(new { service.Name, service.IsEnabled });
    }
}
