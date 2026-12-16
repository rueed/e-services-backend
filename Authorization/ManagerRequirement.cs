using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using PerformanceApi.Data;

namespace PerformanceApi.Authorization;

public class ManagerRequirement : IAuthorizationRequirement { }

public class ManagerHandler : AuthorizationHandler<ManagerRequirement>
{
    private readonly AppDbContext _db;

    public ManagerHandler(AppDbContext db)
    {
        _db = db;
    }

    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        ManagerRequirement requirement)
    {
        var value = context.User.FindFirst("userId")?.Value;
        if (!int.TryParse(value, out var userId)) return;

        var myCode = await _db.Users
            .Where(u => u.Id == userId && u.IsActive)
            .Select(u => u.EmployeeCode)
            .FirstOrDefaultAsync();

        if (myCode == null) return;

        var isManager = await _db.Users
            .AnyAsync(u => u.ManagerCode == myCode && u.IsActive);

        if (isManager) context.Succeed(requirement);
    }
}