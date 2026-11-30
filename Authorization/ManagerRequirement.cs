using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using PerformanceApi.Data;

namespace PerformanceApi.Authorization;

public class ManagerRequirement : IAuthorizationRequirement { }

// A "manager" is anyone who has at least one active employee pointing at him
// via ManagerId (matches commit "Use Manager policy (has direct reports)").
public class ManagerHandler : AuthorizationHandler<ManagerRequirement>
{
    private readonly AppDbContext _db;

    public ManagerHandler(AppDbContext db)
    {
        _db = db;
    }

    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context, ManagerRequirement requirement)
    {
        var value = context.User.FindFirst("userId")?.Value;
        if (!int.TryParse(value, out var userId))
            return;

        var isManager = await _db.Users.AnyAsync(u =>
            u.ManagerId == userId && u.IsActive);

        if (isManager)
            context.Succeed(requirement);
    }
}