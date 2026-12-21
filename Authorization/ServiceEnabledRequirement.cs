using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using PerformanceApi.Data;
using PerformanceApi.Services;

namespace PerformanceApi.Authorization;

public sealed record ServiceEnabledRequirement(string Name) : IAuthorizationRequirement
{
    public const string PerformancePolicy = "PerformanceEnabled";
    public const string TimesheetPolicy = "TimesheetEnabled";
}

public sealed class ServiceEnabledHandler(AppDbContext db, AccountRoles roles) : AuthorizationHandler<ServiceEnabledRequirement>
{
    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context, ServiceEnabledRequirement requirement)
    {
        if (context.User.Identity?.IsAuthenticated != true) return;

        var ct = (context.Resource as HttpContext)?.RequestAborted ?? CancellationToken.None;
        if (int.TryParse(context.User.FindFirst("userId")?.Value, out var userId) &&
            await db.Users.Where(user => user.Id == userId && user.IsActive && !user.IsDeleted)
                .Select(user => user.EmployeeCode).SingleOrDefaultAsync(ct) is { } employeeCode &&
            await roles.CanAccessServiceAsync(employeeCode, requirement.Name, ct))
            context.Succeed(requirement);
    }
}
