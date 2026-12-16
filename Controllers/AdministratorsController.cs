using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PerformanceApi.Dtos;
using PerformanceApi.Services;

namespace PerformanceApi.Controllers;

[ApiController]
[Route("api/admin/administrators")]
[Authorize(Roles = AccountRoles.Admin)]
public sealed class AdministratorsController(AccountRoles roles) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<List<AdministratorDto>>> List(CancellationToken cancellationToken)
    {
        var administrators = await roles.Administrators.AsNoTracking()
            .Where(link => !link.User!.IsDeleted)
            .OrderBy(link => link.User!.FullName)
            .ThenBy(link => link.User!.Id)
            .Select(link => new AdministratorDto(
                link.User!.Id, link.EmployeeCode, link.User.FullName, link.User.Email,
                link.User.DepartmentId, AccountRoles.Admin, link.User.IsActive,
                link.User.PasswordHash != null && link.User.PasswordHash.Trim() != ""))
            .ToListAsync(cancellationToken);

        return Ok(administrators);
    }
}
