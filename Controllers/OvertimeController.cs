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
    /*This method returns true when : 
    *The employee exists.
    *The employee is active.
    *There is no permission record explicitly denying them access to Overtime
    */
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
        //employee object containing : Id , FullName , Department 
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
            overtimeType = request.OvertimeType,
            projectId = request.ProjectId,
            message = "Overtime request submitted successfully."
        });
    }
    [HttpGet("manager/requests")]
    [Authorize(Policy = "Manager")]
    public async Task<IActionResult> GetManagerRequests()
    {
        if (CurrentUserId is not int managerId) return Unauthorized();

        return Ok(await _service.GetManagerRequestsAsync(managerId));
    }

    [HttpPost("manager/review")]
    [Authorize(Policy = "Manager")]
    public async Task<IActionResult> ReviewOvertimeRequests(
        [FromBody] ReviewOvertimeRequestsDto request)
    {
        if (CurrentUserId is not int managerId) return Unauthorized();

        try
        {
            var updatedCount = await _service.ReviewOvertimeRequestsAsync(managerId, request.Decisions);
            return Ok(new { updatedCount, message = "Overtime decisions submitted successfully." });
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
    }

    [HttpPost("manager/approve")]
    [Authorize(Policy = "Manager")]
    public async Task<IActionResult> ApproveOvertimeRequests(
        [FromBody] ApproveOvertimeRequestsDto request)
    {
        if (CurrentUserId is not int managerId) return Unauthorized();

        try
        {
            var updatedCount = await _service.ApproveOvertimeRequestsAsync(
                managerId, request.RequestIds, request.CompensationType);

            return Ok(new
            {
                updatedCount,
                message = "Overtime requests approved successfully."
            });
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
    }

    [HttpPost("manager/reject")]
    [Authorize(Policy = "Manager")]
    public async Task<IActionResult> RejectOvertimeRequests(
        [FromBody] RejectOvertimeRequestsDto request)
    {
        if (CurrentUserId is not int managerId) return Unauthorized();

        try
        {
            var updatedCount = await _service.RejectOvertimeRequestsAsync(
                managerId, request.RequestIds, request.RejectionReason);

            return Ok(new
            {
                updatedCount,
                message = "Overtime requests rejected successfully."
            });
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
    }
}
