using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using PerformanceApi.Data;

namespace PerformanceApi.Authorization;

public class ProjectManagerRequirement : IAuthorizationRequirement { }

public class ProjectManagerHandler(AppDbContext db) : AuthorizationHandler<ProjectManagerRequirement>
{
    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context, ProjectManagerRequirement requirement)
    {
        if (!int.TryParse(context.User.FindFirst("userId")?.Value, out var userId))
            return;

        // Check active reporting relationships even if the JWT was issued earlier.
        bool isProjectManager = await db.Users.AnyAsync(user =>
            user.Id == userId && user.IsActive &&
            db.Users.Any(employee => employee.Id != user.Id &&
                employee.ProjectManagerCode == user.EmployeeCode && employee.IsActive));

        if (isProjectManager)
            context.Succeed(requirement);
    }
}
