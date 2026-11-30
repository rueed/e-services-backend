using Microsoft.AspNetCore.Mvc;
using TimeSheetSystem.Dtos;
using TimeSheetSystem.Services;

namespace TimeSheetSystem.Controllers
{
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

        // Temporary user ID for testing
        // Employee = 101
        // Manager = 100 , 105
        // Project Manager = 99

        private int CurrentUserId => 100;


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
            await _service.DeleteEntry(entryId, CurrentUserId);

            return NoContent();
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

        // Get projects assigned to the current manager

        [HttpGet("manager/projects")]
        public async Task<IActionResult> GetMyProjects()
        {
            return Ok(await _service.GetMyProjects(CurrentUserId));
        }


        // Get tasks belonging to the manager's assigned projects

        [HttpGet("manager/tasks")]
        public async Task<IActionResult> GetTasks()
        {
            return Ok(await _service.GetTasks(CurrentUserId));
        }


        // Create a task under the selected project

        [HttpDelete("manager/tasks/{taskId:int}")]
        public async Task<IActionResult> DeleteTask(int taskId)
        {
            await _service.DeleteTask(taskId, CurrentUserId);
            return NoContent();
        }

        [HttpPost("manager/tasks")]
        public async Task<IActionResult> CreateTask(
            CreateTaskRequest request)
        {
            var task = await _service.AddTask(
                request.Name,
                request.Description ?? "",
                request.StartDate,
                request.EndDate,
                request.ProjectId,
                CurrentUserId);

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


        // Get employees belonging to the manager's team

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

        [HttpGet("manager/tasks/{taskId}/employees")]
        public async Task<IActionResult> GetTaskEmployees(int taskId)
        {
            var team = await _directory
                .GetTeamEmployeeIds(CurrentUserId);

            var assigned = await _service.GetAssignedEmployeeIds(taskId, CurrentUserId);

            return Ok(assigned.Where(id => team.Contains(id)).ToList());
        }


        // Assign a task to employees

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

            await _service.AssignTask(
                taskId,
                request.EmployeeIds,
                CurrentUserId);

            return NoContent();
        }


        // =====================================================
        // Manager Side - Employees Submitted Weeks
        // =====================================================
        //IActionResult allows the same method to return different types of HTTP responses depending on what happens during execution.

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


        [HttpGet("manager/week")]
        public async Task<IActionResult> GetEmployeeWeek(
            int employeeId, DateOnly weekStart)
        {
            if (!await IsInMyTeam(employeeId))
                return NotMyTeam();

            return Ok(await _service.GetWeek(
                employeeId, weekStart));
        }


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
                project.IsActive
            });
        }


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

        [HttpGet("projectmanager/projects")]
        public async Task<IActionResult> GetProjects()
        {
            return Ok(await _service.GetProjects());
        }


        [HttpGet("projectmanager/managers")]
        public async Task<IActionResult> GetManagers()
        {
            return Ok(await _service.GetManagers());
        }


        [HttpGet("projectmanager/projects/{projectId}/managers")]
        public async Task<IActionResult> GetAssignedManagers(
            int projectId)
        {
            return Ok(await _service.GetAssignedManagers(projectId));
        }


        [HttpPost("projectmanager/projects/{projectId}/assign")]
        public async Task<IActionResult> AssignProject(
            int projectId, AssignProjectRequest request)
        {
            await _service.AssignProject(
                projectId,
                request.ManagerIds,
                CurrentUserId);

            return NoContent();
        }
    }
}