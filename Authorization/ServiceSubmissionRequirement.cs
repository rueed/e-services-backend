using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using PerformanceApi.Data;

namespace PerformanceApi.Authorization;

public sealed record ServiceSubmissionRequirement(string Service) : IAuthorizationRequirement
{
    public const string PerformancePolicy = "SubmitPerformance";
    public const string TimesheetPolicy = "SubmitTimesheet";
}

public sealed class ServiceSubmissionHandler(AppDbContext db) : AuthorizationHandler<ServiceSubmissionRequirement>
{
    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context, ServiceSubmissionRequirement requirement)
    {
        if (!int.TryParse(context.User.FindFirst("userId")?.Value, out var userId))
            return;

        var cancellationToken = (context.Resource as HttpContext)?.RequestAborted ?? CancellationToken.None;
        var allowed = await db.Users.AnyAsync(user => user.Id == userId && user.IsActive &&
            !db.ServicesPermissions.Any(permission => permission.EmployeeCode == user.EmployeeCode &&
                permission.Service == requirement.Service && !permission.IsAllowed), cancellationToken);

        if (allowed)
            context.Succeed(requirement);
    }
}
