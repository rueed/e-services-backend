using Microsoft.AspNetCore.Mvc;
using TimeSheetSystem.Dtos;
using TimeSheetSystem.Services;
using Microsoft.AspNetCore.Authorization;
using PerformanceApi.Authorization;
using System.Security.Claims;

namespace TimeSheetSystem.Controllers
{
    [Authorize(Policy = ServiceEnabledRequirement.TimesheetPolicy)]
[ApiController]
[Route("api/timesheet")]
public class TimeSheetController : ControllerBase
    {
        private readonly TimeSheetService _service;
        private readonly IEmployeeDirectory _directory;

        public TimeSheetController(
            TimeSheetService service,
            IEmployeeDirectory directory)
        {
            _service = service;
            _directory = directory;
        }
private int CurrentUserId
{
    get
    {
        var value = User.FindFirst("userId")?.Value;

        if (!int.TryParse(value, out int userId))
        {
            throw new UnauthorizedAccessException(
                "Invalid user identity.");
        }

        return userId;
    }
}

        // =====================================================
        // Helper Methods
        // =====================================================

        private async Task<bool> IsInMyTeam(int employeeId)
        {
            var team = await _directory
                .GetTeamEmployeeIds(CurrentUserId);

            return team.Contains(employeeId);
        }

        private IActionResult NotMyTeam() =>
            StatusCode(StatusCodes.Status403Forbidden,
                new { message = "This employee is not in your team." });


        // =====================================================
        // My Tasks - Shared between all roles
        // =====================================================

        [HttpGet("my-tasks")]
        public async Task<IActionResult> GetMyTasks(
            [FromQuery] DateOnly workDate)
        {
            return Ok(await _service.GetMyTasks(
                CurrentUserId, workDate));
        }


        [HttpGet("week")]
        public async Task<IActionResult> GetWeek(
            [FromQuery] DateOnly weekStart)
        {
            return Ok(await _service.GetWeek(
                CurrentUserId, weekStart));
        }


        [HttpPost("entries")]
        public async Task<IActionResult> AddEntry(
            AddEntryRequest request)
        {
            var entry = await _service.AddEntry(
                CurrentUserId,
                request.WorkDate,
                request.TaskId);

            return Ok(new
            {
                entry.Id,
                entry.TimesheetId,
                entry.TaskId,
                entry.Minutes
            });
        }


        [HttpDelete("entries/{entryId}")]
        public async Task<IActionResult> DeleteEntry(int entryId)
        {
            try
            {
                await _service.DeleteEntry(entryId, CurrentUserId);
                return NoContent();
            }
            catch (KeyNotFoundException ex)
            {
                return NotFound(new { message = ex.Message });
            }
            catch (UnauthorizedAccessException ex)
            {
                return StatusCode(StatusCodes.Status403Forbidden, new { message = ex.Message });
            }
        }


        [HttpPut("day")]
        public async Task<IActionResult> SaveDay(
            SaveDayRequest request)
        {
            await _service.SaveDay(
                CurrentUserId,
                request.WorkDate,
                request.Entries);

            return NoContent();
        }


        [HttpPost("submit")]
        [Authorize(Policy = ServiceSubmissionRequirement.TimesheetPolicy)]
        public async Task<IActionResult> SubmitWeek(
            SubmitWeekRequest request)
        {
            var sheets = await _service.SubmitWeek(
                request.WeekStart, CurrentUserId);

            return Ok(new
            {
                status = sheets.First().Status,
                totalMinutes = sheets.Sum(
                    s => s.Entries.Sum(e => e.Minutes))
            });
        }


        [HttpGet("history")]
        public async Task<IActionResult> History(
            DateOnly? fromDate, DateOnly? toDate)
        {
            var result = await _service.GetHistory(
                CurrentUserId, fromDate, toDate);

            return Ok(result);
        }


        // =====================================================
        // Manager Side - Add Task
        // =====================================================

        [Authorize(Policy = "Manager")]
        [HttpGet("manager/me")]
        [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
        public IActionResult GetCurrentManager()
        {
            return Ok(new { Id = CurrentUserId });
        }

        // Get projects assigned to the current manager

        [Authorize(Policy = "Manager")]
        [HttpGet("manager/projects")]
        public async Task<IActionResult> GetMyProjects()
        {
            return Ok(await _service.GetMyProjects(CurrentUserId));
        }


        // Get all tasks for a project assigned to the current manager

        [Authorize(Policy = "Manager")]
        [HttpGet("manager/tasks")]
        public async Task<IActionResult> GetTasks([FromQuery] int projectId)
        {
            if (projectId <= 0)
                return BadRequest(new { message = "Select a project first." });

            try
            {
                return Ok(await _service.GetTasks(CurrentUserId, projectId));
            }
            catch (UnauthorizedAccessException ex)
            {
                return StatusCode(StatusCodes.Status403Forbidden, new { message = ex.Message });
            }
        }


        // Create a task under the selected project

        [Authorize(Policy = "Manager")]
        [HttpDelete("manager/tasks/{taskId:int}")]
        public async Task<IActionResult> DeleteTask(int taskId)
        {
            try
            {
                await _service.DeleteTask(taskId, CurrentUserId);
                return NoContent();
            }
            catch (UnauthorizedAccessException ex)
            {
                return StatusCode(StatusCodes.Status403Forbidden, new { message = ex.Message });
            }
        }

        [Authorize(Policy = "Manager")]
        [HttpPost("manager/tasks")]
        public async Task<IActionResult> CreateTask(
            CreateTaskRequest request)
        {
            int managerId = CurrentUserId;

            try
            {
                var task = await _service.AddTask(
                    request.Name,
                    request.Description ?? "",
                    request.StartDate,
                    request.EndDate,
                    request.ProjectId,
                    managerId);

                return Ok(new
                {
                    task.Id,
                    task.Name,
                    task.Description,
                    task.StartDate,
                    task.EndDate,
                    task.ProjectId
                });
            }
            catch (UnauthorizedAccessException ex)
            {
                return StatusCode(StatusCodes.Status403Forbidden, new { message = ex.Message });
            }
        }


        // Get employees belonging to the manager's team

        [Authorize(Policy = "Manager")]
        [HttpGet("manager/employees")]
        public async Task<IActionResult> GetEmployees()
        {
            var team = await _directory
                .GetTeamEmployeeIds(CurrentUserId);

            var employees = await _service.GetEmployees();

            return Ok(employees
                .Where(e => team.Contains(e.Id))
                .ToList());
        }


        // Employees already assigned to the selected task

        [Authorize(Policy = "Manager")]
        [HttpGet("manager/tasks/{taskId}/employees")]
        public async Task<IActionResult> GetTaskEmployees(int taskId)
        {
            var team = await _directory
                .GetTeamEmployeeIds(CurrentUserId);

            try
            {
                var assigned = await _service.GetAssignedEmployeeIds(taskId, CurrentUserId);
                return Ok(assigned.Where(id => team.Contains(id)).ToList());
            }
            catch (UnauthorizedAccessException ex)
            {
                return StatusCode(StatusCodes.Status403Forbidden, new { message = ex.Message });
            }
        }


        // Assign a task to employees

        [Authorize(Policy = "Manager")]
        [HttpPost("manager/tasks/{taskId}/assign")]
        public async Task<IActionResult> AssignTask(
            int taskId, AssignTaskRequest request)
        {
            if (request.EmployeeIds == null ||
                request.EmployeeIds.Count == 0)
            {
                return BadRequest(new
                {
                    message = "Select at least one employee."
                });
            }

            var team = await _directory
                .GetTeamEmployeeIds(CurrentUserId);

            if (request.EmployeeIds.Any(id => !team.Contains(id)))
                return NotMyTeam();

            try
            {
                await _service.AssignTask(
                    taskId,
                    request.EmployeeIds,
                    CurrentUserId);

                return NoContent();
            }
            catch (UnauthorizedAccessException ex)
            {
                return StatusCode(StatusCodes.Status403Forbidden, new { message = ex.Message });
            }
        }


        // =====================================================
        // Manager Side - Employees Submitted Weeks
        // =====================================================
        //IActionResult allows the same method to return different types of HTTP responses depending on what happens during execution.

        [Authorize(Policy = "Manager")]
        [HttpGet("manager/submitted-weeks")]
        public async Task<IActionResult> GetSubmittedWeeks(
            string status = "Submitted")
        {
            var team = await _directory
                .GetTeamEmployeeIds(CurrentUserId);

            var weeks = await _service.GetSubmittedWeeks(status);

            return Ok(weeks
                .Where(w => team.Contains(w.EmployeeId))
                .ToList());
        }


        [Authorize(Policy = "Manager")]
        [HttpGet("manager/week")]
        public async Task<IActionResult> GetEmployeeWeek(
            int employeeId, DateOnly weekStart)
        {
            if (!await IsInMyTeam(employeeId))
                return NotMyTeam();

            return Ok(await _service.GetWeek(
                employeeId, weekStart));
        }


        [Authorize(Policy = "Manager")]
        [HttpPost("manager/approve")]
        public async Task<IActionResult> Approve(
            ReviewRequest request)
        {
            if (!await IsInMyTeam(request.EmployeeId))
                return NotMyTeam();

            await _service.ApproveWeek(
                request.EmployeeId,
                request.WeekStart,
                CurrentUserId);

            return NoContent();
        }


        [Authorize(Policy = "Manager")]
        [HttpPost("manager/reject")]
        public async Task<IActionResult> Reject(
            ReviewRequest request)
        {
            if (!await IsInMyTeam(request.EmployeeId))
                return NotMyTeam();

            await _service.RejectWeek(
                request.EmployeeId,
                request.WeekStart,
                CurrentUserId);

            return NoContent();
        }


        // =====================================================
        // Project Manager Side - Add Project
        // =====================================================

        [Authorize(Policy = "ProjectManager")]
        [HttpPost("projectmanager/projects")]
        public async Task<IActionResult> AddProject(
            CreateProjectRequest request)
        {
            var project = await _service.AddProject(
                request.Name,
                request.Description,
                request.TotalHours,
                request.StartDate,
                request.EndDate,
                CurrentUserId);

            return Ok(new
            {
                project.Id,
                project.Name,
                project.Description,
                project.TotalHours,
                project.IsActive,
                project.StartDate,
                project.EndDate
            });
        }


        [Authorize(Policy = "ProjectManager")]
        [HttpDelete("projectmanager/projects/{projectId:int}")]
        public async Task<IActionResult> DeleteProject(int projectId)
        {
            try
            {
                await _service.DeleteProject(projectId, CurrentUserId);
                return NoContent();
            }
            catch (KeyNotFoundException)
            {
                return NotFound(new { message = "Project not found." });
            }
            catch (UnauthorizedAccessException)
            {
                return StatusCode(StatusCodes.Status403Forbidden,
                    new { message = "Only the project creator can delete this project." });
            }
        }

        [Authorize(Policy = "ProjectManager")]
        [HttpGet("projectmanager/projects")]
        public async Task<IActionResult> GetProjects()
        {
            return Ok(await _service.GetProjects(CurrentUserId));
        }


        [Authorize(Policy = "ProjectManager")]
        [HttpGet("projectmanager/managers")]
        public async Task<IActionResult> GetManagers()
        {
            return Ok(await _service.GetManagers(CurrentUserId));
        }


        [Authorize(Policy = "ProjectManager")]
        [HttpGet("projectmanager/projects/{projectId}/managers")]
        public async Task<IActionResult> GetAssignedManagers(
            int projectId)
        {
            try
            {
                return Ok(await _service.GetAssignedManagers(projectId, CurrentUserId));
            }
            catch (KeyNotFoundException)
            {
                return NotFound(new { message = "Project not found." });
            }
        }

        [Authorize(Policy = "ProjectManager")]
        [HttpPost("projectmanager/projects/{projectId}/assign")]
        public async Task<IActionResult> AssignProject(
            int projectId, AssignProjectRequest request)
        {
            try
            {
                await _service.AssignProject(projectId, request.ManagerIds, CurrentUserId);
                return NoContent();
            }
            catch (KeyNotFoundException)
            {
                return NotFound(new { message = "Project not found." });
            }
        }

        [Authorize(Policy = "ProjectManager")]
        [HttpDelete("projectmanager/projects/{projectId:int}/managers/{managerId:int}")]
        public async Task<IActionResult> RemoveManagerAssignment(int projectId, int managerId)
        {
            try
            {
                await _service.RemoveManagerAssignment(projectId, managerId, CurrentUserId);
                return NoContent();
            }
            catch (KeyNotFoundException)
            {
                return NotFound(new { message = "Project not found." });
            }
        }
    }
}
