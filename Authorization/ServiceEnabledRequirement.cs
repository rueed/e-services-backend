using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using PerformanceApi.Data;

namespace PerformanceApi.Authorization;

public sealed record ServiceEnabledRequirement(string Name) : IAuthorizationRequirement
{
    public const string PerformancePolicy = "PerformanceEnabled";
    public const string TimesheetPolicy = "TimesheetEnabled";
}

public sealed class ServiceEnabledHandler(AppDbContext db) : AuthorizationHandler<ServiceEnabledRequirement>
{
    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context, ServiceEnabledRequirement requirement)
    {
        if (context.User.Identity?.IsAuthenticated != true) return;

        var ct = (context.Resource as HttpContext)?.RequestAborted ?? CancellationToken.None;
        if (await db.ConfiguredServices.AnyAsync(s => s.Name == requirement.Name && s.IsEnabled, ct))
            context.Succeed(requirement);
    }
}
