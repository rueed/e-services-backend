using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using PerformanceApi.Data;
using PerformanceApi.Dtos;
using PerformanceApi.Services;

namespace PerformanceApi.Controllers;

[ApiController]
[Authorize] // the user logged in (bearer token valid? means Only authenticated users can access these  endpoints )
[Route("api/overtime")]
public class OvertimeController : ControllerBase
{
    private readonly OvertimeService _service;
    private readonly AppDbContext _db;
    private readonly AccountRoles _roles;

    public OvertimeController(OvertimeService service, AppDbContext db, AccountRoles roles)
    {
        _service = service;
        _db = db;
        _roles = roles;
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
    // Overtime is a catalog service: the admin adds it in Service Management, can disable or restrict it,
    // and the same rule decides whether the dashboard shows it (ServicesController).
    private async Task<bool> CanUseOvertimeAsync(int employeeId)
    {
        var employeeCode = await _db.Users
            .Where(user => user.Id == employeeId && user.IsActive && !user.IsDeleted)
            .Select(user => user.EmployeeCode).SingleOrDefaultAsync();
        return employeeCode != null &&
            await _roles.CanAccessServiceAsync(employeeCode, "Overtime", HttpContext.RequestAborted);
    }

    [HttpGet("notification-counts")]
    [HttpPost("notification-counts")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> GetNotificationCounts(
        [FromServices] IAuthorizationService authorization,
        [FromQuery] DateTime? submissionsSeen = null,
        [FromQuery] DateTime? followUpSeen = null,
        [FromBody(EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow)] SeenApprovals? seen = null)
    {
        if (CurrentUserId is not int userId) return Unauthorized();
        if (!await CanUseOvertimeAsync(userId)) return Forbid();

        var manager = await authorization.AuthorizeAsync(User, "Manager");
        var projectManager = await authorization.AuthorizeAsync(User, "ProjectManager");
        return Ok(await _service.GetNotificationCountsAsync(
            userId, manager.Succeeded, projectManager.Succeeded, submissionsSeen, followUpSeen, seen));
    }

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

    [HttpGet("projects")]
    public async Task<IActionResult> GetAssignedProjects()
    {
        if (CurrentUserId is not int employeeId) return Unauthorized();//401 Unauthorized,
        if (!await CanUseOvertimeAsync(employeeId)) return Forbid();

        var projects = await _service
            .GetAssignedProjectsAsync(employeeId);

        return Ok(projects);
    }

    [HttpGet("requests/returned")]
    public async Task<IActionResult> GetReturnedRequests([FromQuery] OvertimeFilters filters)
    {
        if (CurrentUserId is not int employeeId) return Unauthorized();
        if (!await CanUseOvertimeAsync(employeeId)) return Forbid();

        return Ok(await _service.GetReturnedRequestsAsync(employeeId, filters));
    }

    [HttpPost("requests/{requestId:int}/resubmit")]
    public async Task<IActionResult> ResubmitOvertimeRequest(
        int requestId, [FromBody] ResubmitOvertimeRequestDto changes)
    {
        if (CurrentUserId is not int employeeId) return Unauthorized();
        if (!await CanUseOvertimeAsync(employeeId)) return Forbid();

        bool updated = await _service.ResubmitOvertimeRequestAsync(employeeId, requestId, changes);
        if (!updated) return NotFound(new { message = "This request is no longer available for editing." });

        return Ok(new { id = requestId, message = "Overtime request resubmitted successfully." });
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
    [HttpGet("requests/{requestId:int}/history")]
    public async Task<IActionResult> GetEmployeeRequestHistory(int requestId)
    {
        if (CurrentUserId is not int employeeId) return Unauthorized();
        if (!await CanUseOvertimeAsync(employeeId)) return Forbid();

        var history = await _service.GetEmployeeRequestHistoryAsync(employeeId, requestId);
        return history == null ? NotFound() : Ok(history);
    }
    //======================================= for project manager 
    [HttpGet("project-manager/requests")]
    [Authorize(Policy = "ProjectManager")]
    public async Task<IActionResult> GetProjectManagerRequests([FromQuery] OvertimeFilters filters)
    {
        if (CurrentUserId is not int managerId) return Unauthorized();
        return Ok(await _service.GetProjectManagerRequestsAsync(managerId, approved: false, filters));
    }

    [HttpGet("project-manager/project-totals")]
    [Authorize(Policy = "ProjectManager")]
    public async Task<IActionResult> GetProjectOvertimeTotals([FromQuery] OvertimeFilters filters)
    {
        if (CurrentUserId is not int managerId) return Unauthorized();
        return Ok(await _service.GetProjectOvertimeTotalsAsync(managerId, filters));
    }

    [HttpGet("project-manager/history")]
    [Authorize(Policy = "ProjectManager")]
    public async Task<IActionResult> GetApprovedProjectRequests([FromQuery] OvertimeFilters filters)
    {
        if (CurrentUserId is not int managerId) return Unauthorized();
        return Ok(await _service.GetProjectManagerRequestsAsync(managerId, approved: true, filters));
    }

    [HttpGet("project-manager/requests/{requestId:int}")]
    [Authorize(Policy = "ProjectManager")]
    public async Task<IActionResult> GetProjectRequest(int requestId)
    {
        if (CurrentUserId is not int managerId) return Unauthorized();
        var request = await _service.GetProjectRequestAsync(managerId, requestId);
        return request == null ? NotFound() : Ok(request);
    }


    [HttpGet("project-manager/requests/{requestId:int}/history")]
    [Authorize(Policy = "ProjectManager")]
    public async Task<IActionResult> GetProjectRequestHistory(int requestId)
    {
        if (CurrentUserId is not int managerId) return Unauthorized();
        var history = await _service.GetProjectRequestHistoryAsync(managerId, requestId);
        return history == null ? NotFound() : Ok(history);
    }

    [HttpPost("project-manager/review")]
    [Authorize(Policy = "ProjectManager")]
    public async Task<IActionResult> ReviewProjectRequests([FromBody] ProjectOvertimeReviewDto request)
    {
        if (CurrentUserId is not int managerId) return Unauthorized();

        try
        {
            var updatedCount = await _service.ReviewProjectRequestsAsync(managerId, request.Decisions);
            return Ok(new { updatedCount, message = "Project overtime decisions submitted successfully." });
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
    }
    //======================================= for manager 
    [HttpGet("manager/requests/{requestId:int}/history")]
    [Authorize(Policy = "Manager")]
    public async Task<IActionResult> GetManagerRequestHistory(int requestId)
    {
        if (CurrentUserId is not int managerId) return Unauthorized();
        var history = await _service.GetManagerRequestHistoryAsync(managerId, requestId);
        return history == null ? NotFound() : Ok(history);
    }

    [HttpGet("manager/requests")]
    [Authorize(Policy = "Manager")]
    public async Task<IActionResult> GetManagerRequests([FromQuery] OvertimeFilters filters)
    {
        if (CurrentUserId is not int managerId) return Unauthorized();

        return Ok(await _service.GetManagerRequestsAsync(managerId, filters));
    }

    [HttpGet("manager/follow-up")]
    [Authorize(Policy = "Manager")]
    public async Task<IActionResult> GetManagerFollowUp([FromQuery] OvertimeFilters filters)
    {
        if (CurrentUserId is not int managerId) return Unauthorized();
        return Ok(await _service.GetManagerFollowUpAsync(managerId, filters));
    }

    [HttpPost("manager/review")]
    [Authorize(Policy = "Manager")]
    public async Task<IActionResult> ReviewOvertimeRequests(
        [FromBody] ReviewOvertimeRequestsDto request, [FromQuery] bool followUp = false)
    {
        if (CurrentUserId is not int managerId) return Unauthorized();

        try
        {
            var requiredStatus = followUp ? "ReturnedByProjectManager" : "Submitted";
            var updatedCount = await _service.ReviewOvertimeRequestsAsync(
                managerId, request.Decisions, requiredStatus);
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
                message = "Overtime requests returned to employees."
            });
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
    }
}
