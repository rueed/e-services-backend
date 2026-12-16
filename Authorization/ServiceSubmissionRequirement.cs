using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using PerformanceApi.Data;
using PerformanceApi.Services;

namespace PerformanceApi.Authorization;

public sealed record ServiceSubmissionRequirement(string Service) : IAuthorizationRequirement
{
    public const string PerformancePolicy = "SubmitPerformance";
    public const string TimesheetPolicy = "SubmitTimesheet";
}

public sealed class ServiceSubmissionHandler(AppDbContext db, AccountRoles roles) : AuthorizationHandler<ServiceSubmissionRequirement>
{
    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context, ServiceSubmissionRequirement requirement)
    {
        if (!int.TryParse(context.User.FindFirst("userId")?.Value, out var userId))
            return;

        var cancellationToken = (context.Resource as HttpContext)?.RequestAborted ?? CancellationToken.None;
        var employeeCode = await db.Users.Where(user => user.Id == userId && user.IsActive)
            .Select(user => user.EmployeeCode).SingleOrDefaultAsync(cancellationToken);

        if (employeeCode != null && await roles.CanSubmitAsync(employeeCode, requirement.Service, cancellationToken))
            context.Succeed(requirement);
    }
}
