using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using PerformanceApi.Data;
using PerformanceApi.Dtos;
using PerformanceApi.Services;

namespace PerformanceApi.Controllers;

[ApiController]
[Authorize]
[Route("api/overtime")]
public class OvertimeController : ControllerBase
{
    private readonly OvertimeService _service;
    private readonly AppDbContext _db;

    public OvertimeController(OvertimeService service, AppDbContext db)
    {
        _service = service;
        _db = db;
    }

    // Retrieve the authenticated user's ID from the JWT token.
    private int? CurrentUserId
    {
        get
        {
            //read the logged-in user's id 
            // out of the JWT token and give it back as a number,
            var userId = User.FindFirstValue("userId");

            if (!int.TryParse(userId, out int id))
            {
                return null;
            }

            return id;
        }
    }

    private async Task<bool> CanUseOvertimeAsync(int employeeId)
    {
        return await _db.Users.AnyAsync(user =>
            user.Id == employeeId && user.IsActive &&
            !_db.ServicesPermissions.Any(permission =>
                permission.EmployeeCode == user.EmployeeCode &&
                permission.Service == "Overtime" && !permission.IsAllowed));
    }

    // Retrieve employee name and department.
    [HttpGet("employee")]
    public async Task<IActionResult> GetEmployeeInformation()
    {
        if (CurrentUserId is not int employeeId) return Unauthorized();
        if (!await CanUseOvertimeAsync(employeeId)) return Forbid();

        var employee = await _service
            .GetEmployeeInformationAsync(employeeId);

        return Ok(employee);
    }

    // Retrieve the projects assigned to the employee.
    [HttpGet("projects")]
    public async Task<IActionResult> GetAssignedProjects()
    {
        if (CurrentUserId is not int employeeId) return Unauthorized();//401 Unauthorized,
        if (!await CanUseOvertimeAsync(employeeId)) return Forbid();

        var projects = await _service
            .GetAssignedProjectsAsync(employeeId);

        return Ok(projects);
    }

    // Validate and submit a new overtime request.
    [HttpPost("requests")]
    public async Task<IActionResult> SubmitOvertimeRequest(
        [FromBody] SaveOvertimeRequestDto request)
    {
        if (CurrentUserId is not int employeeId) return Unauthorized();
        if (!await CanUseOvertimeAsync(employeeId)) return Forbid();

        int requestId = await _service
            .SubmitOvertimeRequestAsync(employeeId, request);

        return Ok(new
        {
            id = requestId,
            message = "Overtime request submitted successfully."
        });
    }
}