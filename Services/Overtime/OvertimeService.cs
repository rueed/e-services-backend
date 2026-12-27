using Microsoft.EntityFrameworkCore;
using PerformanceApi.Data;
using PerformanceApi.Models;
using PerformanceApi.Dtos;
using TimeSheetSystem.Exceptions;

namespace PerformanceApi.Services;

public class OvertimeService
{
    private static readonly TimeZoneInfo OvertimeTimeZone = TimeZoneInfo.FindSystemTimeZoneById("Asia/Amman");
    private readonly AppDbContext _db;
    private readonly ManagerOvertimeService _managerService;
    private readonly ProjectManagerOvertimeService _projectManagerService;
    private readonly OvertimePeriodService _periodService;

    public OvertimeService(
        AppDbContext db,
        ManagerOvertimeService managerService,
        ProjectManagerOvertimeService projectManagerService,
        OvertimePeriodService periodService)
    {
        _db = db;
        _managerService = managerService;
        _projectManagerService = projectManagerService;
        _periodService = periodService;
    }

    public async Task<OvertimeNotificationCountsDto> GetNotificationCountsAsync(
        int userId, bool isManager, bool isProjectManager,
        DateTime? submissionsSeen = null, DateTime? followUpSeen = null, SeenApprovals? seen = null)
    {
        int[] readIds = seen?.Submissions ?? [];
        var submissions = OvertimeQueries.ForNotifications(_db, _db.OvertimeRequests,
            seen?.SubmissionsFilters, OvertimeQueries.ListView.Employee);
        var mySubmissions = await submissions.CountAsync(request =>
            request.EmployeeId == userId &&
            (request.Status == "ReturnedByManager" ||
             (request.Status == "Approved" && !EF.Parameter(readIds).Contains(request.Id) &&
              request.ReviewedAt > (submissionsSeen ?? DateTime.MinValue))));

        int employees = 0;
        int followUp = 0;
        if (isManager)
            (employees, followUp) = await _managerService.GetActionCountsAsync(userId, followUpSeen, seen?.FollowUp ?? [],
                seen?.EmployeesFilters, seen?.FollowUpFilters);

        var projectRequests = isProjectManager
            ? await _projectManagerService.GetActionCountAsync(userId, seen?.ProjectFilters)
            : 0;

        return new OvertimeNotificationCountsDto(mySubmissions, employees, followUp, projectRequests);
    }

    // Shared methods used by all employees.

    public async Task<OvertimeEmployeeDto> GetEmployeeInformationAsync(int employeeId)
    {
        var employee = await _db.Users
            .Include(user => user.Department)
            .FirstOrDefaultAsync(user => user.Id == employeeId);

        if (employee == null)
        {
            throw new BusinessException("Employee not found.");
        }

        return new OvertimeEmployeeDto(
            employee.Id,
            employee.FullName,
            employee.Department?.Name ?? string.Empty
        );
    }

    public async Task<List<OvertimeProjectDto>> GetAssignedProjectsAsync(int employeeId)
    {
        return await _db.Projects
            .Where(project => project.IsActive &&
                (project.ManagerAssignments.Any(assignment => assignment.ManagerId == employeeId) ||
                 _db.TaskAssignments.Any(assignment =>
                     assignment.EmployeeId == employeeId && assignment.Task.IsActive &&
                     assignment.Task.ProjectId == project.Id)))
            .OrderBy(project => project.Name)
            .Select(project => new OvertimeProjectDto(project.Id, project.Name))
            .ToListAsync();
    }

    private int CalculateTotalMinutes(
        DateTime startDateTime,
        DateTime endDateTime)
    {
        // Throw if the total minutes exceed the range of int.
        return checked((int)(endDateTime - startDateTime).TotalMinutes);
    }

    private void ValidateOvertimeRequest(SaveOvertimeRequestDto request)
    {
        if (request.OvertimeType is not ("Normal" or "Project"))
        {
            throw new BusinessException("Overtime type must be Normal or Project.");
        }

        if (request.OvertimeType == "Normal" && request.ProjectId is not null)
        {
            throw new BusinessException("Normal overtime cannot specify a project.");
        }

        var start = request.StartDateTime;
        var end = request.EndDateTime;
        if (start == default || end == default)
            throw new BusinessException("Start and end dates and times are required.");

        // Overtime dates and times are entered in Jordan local time.
        if (start.Kind != DateTimeKind.Unspecified || end.Kind != DateTimeKind.Unspecified)
            throw new BusinessException("Use Jordan local time without a time zone offset.");

        // Whole-minute values prevent fractional minutes from being lost.
        if (start.Ticks % TimeSpan.TicksPerMinute != 0 || end.Ticks % TimeSpan.TicksPerMinute != 0)
            throw new BusinessException("Enter times in whole minutes.");

        if (end <= start || (end - start).TotalMinutes > int.MaxValue)
            throw new BusinessException("Enter a valid interval ending after the start.");

        var now = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, OvertimeTimeZone);
        if (end > now)
        {
            throw new BusinessException("You cannot submit an overtime request before it has ended.");
        }

        if (string.IsNullOrWhiteSpace(request.Reason))
        {
            throw new BusinessException(
                "Please provide a reason for overtime."
            );
        }

        if (request.Reason.Length > 500)
        {
            throw new BusinessException(
                "The reason cannot exceed 500 characters."
            );
        }

        if (request.OvertimeType == "Project" &&
            (request.ProjectId == null || request.ProjectId <= 0))
        {
            throw new BusinessException("Please select a valid project.");
        }
    }

    private async Task ValidateExistingRequestsAsync(
        int employeeId,
        SaveOvertimeRequestDto request,
        int? excludedRequestId = null)
    {
        bool hasOverlap = await _db.OvertimeRequests.AnyAsync(existing =>
            existing.EmployeeId == employeeId &&
            existing.Id != excludedRequestId &&
            existing.Status != "Rejected" &&
            existing.StartDateTime < request.EndDateTime &&
            existing.EndDateTime > request.StartDateTime
        );

        if (hasOverlap)
        {
            throw new BusinessException(
                "An overtime request already exists for the selected date and time period.");
        }
    }

    private async Task ValidateProjectPeriodAsync(SaveOvertimeRequestDto request)
    {
        if (request.OvertimeType != "Project")
            return;

        var project = await _db.Projects
            .Where(project => project.Id == request.ProjectId)
            .Select(project => new { project.StartDate, project.EndDate })
            .SingleOrDefaultAsync();

        if (project == null || project.StartDate is not DateOnly startDate ||
            project.EndDate is not DateOnly endDate)
        {
            throw new BusinessException("The selected project must have a start date and an end date.");
        }

        if (DateOnly.FromDateTime(request.StartDateTime) < startDate ||
            DateOnly.FromDateTime(request.EndDateTime) > endDate)
        {
            throw new BusinessException(
                $"Overtime must start and end within the project period ({startDate:yyyy-MM-dd} to {endDate:yyyy-MM-dd}).");
        }
    }

    public async Task<int> SubmitOvertimeRequestAsync(
        int employeeId,
        SaveOvertimeRequestDto request)
    {
        ValidateOvertimeRequest(request);
        await using var transaction = await _db.Database.BeginTransactionAsync();
        await OvertimePeriodService.LockAsync(_db);
        // Prevent concurrent submissions from creating overlapping requests.
        await LockEmployeeAsync(employeeId);

        // New project requests require an active project assignment.
        if (request.ProjectId is int projectId)
        {
            var projects = await GetAssignedProjectsAsync(employeeId);
            if (!projects.Any(project => project.Id == projectId))
            {
                throw new BusinessException("The selected project is inactive or you are not assigned to it.");
            }
        }

        await ValidateProjectPeriodAsync(request);
        await ValidateExistingRequestsAsync(employeeId, request);

        int totalMinutes = CalculateTotalMinutes(request.StartDateTime, request.EndDateTime);

        var overtimeRequest = new OvertimeRequest
        {
            EmployeeId = employeeId,
            OvertimeType = request.OvertimeType,
            ProjectId = request.ProjectId,
            StartDateTime = request.StartDateTime,
            EndDateTime = request.EndDateTime,
            TotalMinutes = totalMinutes,
            Reason = request.Reason.Trim(),
            Status = "Submitted",
            SubmittedAt = DateTime.UtcNow
        };

        // Save the request and its first history event together.
        _db.OvertimeRequests.Add(overtimeRequest);
        await _periodService.AssignEntriesAsync(overtimeRequest, request.StartDateTime, request.EndDateTime);
        _db.OvertimeHistoryEvents.Add(new OvertimeHistoryEvent(
            overtimeRequest, OvertimeHistoryAction.Submitted, employeeId, "Employee",
            overtimeRequest.Status, null, null, overtimeRequest.SubmittedAt));

        await _db.SaveChangesAsync();
        await transaction.CommitAsync();

        return overtimeRequest.Id;
    }

    private Task LockEmployeeAsync(int employeeId)
    {
        // Acquire an update lock on the employee row until the transaction finishes.
        return _db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT Id FROM dbo.Users WITH (UPDLOCK, HOLDLOCK) WHERE Id = {employeeId}");
    }

    public async Task<bool> ResubmitOvertimeRequestAsync(
        int employeeId, int requestId, ResubmitOvertimeRequestDto changes)
    {
        await using var transaction = await _db.Database.BeginTransactionAsync();
        await OvertimePeriodService.LockAsync(_db);
        await LockEmployeeAsync(employeeId);

        var request = await _db.OvertimeRequests.SingleOrDefaultAsync(requestInDB =>
            requestInDB.Id == requestId && requestInDB.EmployeeId == employeeId && requestInDB.Status == "ReturnedByManager");
        if (request == null) return false;

        // Keep the original overtime type and project when resubmitting.
        var updatedRequest = new SaveOvertimeRequestDto(
            request.OvertimeType, request.ProjectId, changes.StartDateTime, changes.EndDateTime, changes.Reason);

        ValidateOvertimeRequest(updatedRequest);
        await ValidateProjectPeriodAsync(updatedRequest);
        await ValidateExistingRequestsAsync(employeeId, updatedRequest, request.Id);
        await _periodService.AssignEntriesAsync(request, updatedRequest.StartDateTime, updatedRequest.EndDateTime, resubmitting: true);

        var submittedAt = DateTime.UtcNow;
        _db.OvertimeHistoryEvents.Add(new OvertimeHistoryEvent(
            request, OvertimeHistoryAction.Resubmitted, employeeId, "Employee",
            "Submitted", request.CompensationType, null, submittedAt));

        request.StartDateTime = updatedRequest.StartDateTime;
        request.EndDateTime = updatedRequest.EndDateTime;
        request.Reason = updatedRequest.Reason.Trim();
        request.TotalMinutes = CalculateTotalMinutes(updatedRequest.StartDateTime, updatedRequest.EndDateTime);
        request.Status = "Submitted";
        request.SubmittedAt = submittedAt;
        request.ReviewedBy = null;
        request.ReviewedAt = null;
        // Compensation stays assigned through returns and resubmissions.
        request.RejectionReason = null;

        await _db.SaveChangesAsync();
        await transaction.CommitAsync();
        return true;
    }

    public Task<OvertimeRequestList> GetReturnedRequestsAsync(int employeeId, OvertimeFilters filters)
    {
        var requests = _db.OvertimeRequests.Where(request =>
            request.EmployeeId == employeeId &&
            (request.Status == "Submitted" || request.Status == "ApprovedByManager" ||
             request.Status == "ReturnedByProjectManager" || request.Status == "ReturnedByManager" ||
             request.Status == "Approved"));
        return OvertimeQueries.ListAsync(_db, requests, filters, OvertimeQueries.ListView.Employee);
    }

    public Task<List<OvertimeHistoryEventDto>?> GetEmployeeRequestHistoryAsync(int employeeId, int requestId)
    {
        var requests = _db.OvertimeRequests.Where(request =>
            request.Id == requestId && request.EmployeeId == employeeId);
        return OvertimeQueries.GetRequestHistoryAsync(_db, requests);
    }

    // Existing controller entry points delegate to the corresponding workflow service.
    public Task<OvertimeRequestList> GetManagerRequestsAsync(int managerId, OvertimeFilters filters) =>
        _managerService.GetManagerRequestsAsync(managerId, filters);

    public Task<OvertimeRequestList> GetManagerFollowUpAsync(int managerId, OvertimeFilters filters) =>
        _managerService.GetManagerFollowUpAsync(managerId, filters);

    public Task<List<OvertimeHistoryEventDto>?> GetManagerRequestHistoryAsync(int managerId, int requestId) =>
        _managerService.GetManagerRequestHistoryAsync(managerId, requestId);

    public Task<int> ApproveOvertimeRequestsAsync(
        int managerId, IReadOnlyCollection<int>? requestIds, string? compensationType) =>
        _managerService.ApproveOvertimeRequestsAsync(managerId, requestIds, compensationType);

    public Task<int> RejectOvertimeRequestsAsync(
        int managerId, IReadOnlyCollection<int>? requestIds, string? rejectionReason) =>
        _managerService.RejectOvertimeRequestsAsync(managerId, requestIds, rejectionReason);

    public Task<int> ReviewOvertimeRequestsAsync(
        int managerId, IReadOnlyCollection<OvertimeDecisionDto?>? decisions, string? requiredStatus = "Submitted") =>
        _managerService.ReviewOvertimeRequestsAsync(managerId, decisions, requiredStatus);

    public Task<List<ProjectOvertimeTotalDto>> GetProjectOvertimeTotalsAsync(int projectManagerId, OvertimeFilters filters) =>
        _projectManagerService.GetProjectOvertimeTotalsAsync(projectManagerId, filters);

    public Task<OvertimeRequestList> GetProjectManagerRequestsAsync(int projectManagerId, bool approved, OvertimeFilters filters) =>
        _projectManagerService.GetProjectManagerRequestsAsync(projectManagerId, approved, filters);

    public Task<OvertimeRequestDto?> GetProjectRequestAsync(int projectManagerId, int requestId) =>
        _projectManagerService.GetProjectRequestAsync(projectManagerId, requestId);

    public Task<List<OvertimeHistoryEventDto>?> GetProjectRequestHistoryAsync(int projectManagerId, int requestId) =>
        _projectManagerService.GetProjectRequestHistoryAsync(projectManagerId, requestId);

    public Task<int> ReviewProjectRequestsAsync(
        int projectManagerId, IReadOnlyCollection<ProjectOvertimeDecisionDto?>? decisions) =>
        _projectManagerService.ReviewProjectRequestsAsync(projectManagerId, decisions);
}
