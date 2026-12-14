using Microsoft.EntityFrameworkCore;
using PerformanceApi.Data;
using PerformanceApi.Models;
using PerformanceApi.Dtos;
using TimeSheetSystem.Exceptions;
using TimeSheetSystem.Services;

namespace PerformanceApi.Services;

public class OvertimeService
{
    private static readonly TimeZoneInfo OvertimeTimeZone = TimeZoneInfo.FindSystemTimeZoneById("Asia/Amman");
    private readonly AppDbContext _db;
    private readonly IEmployeeDirectory _employeeDirectory;

    public OvertimeService(
        AppDbContext db,
        IEmployeeDirectory employeeDirectory)
    {
        _db = db;
        _employeeDirectory = employeeDirectory;
    }

    public async Task<OvertimeEmployeeDto> GetEmployeeInformationAsync(int employeeId)
    {
        var employee = await _db.Users
            .Include(x => x.Department)
            .FirstOrDefaultAsync(x => x.Id == employeeId);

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
        var projectIds = await _db.TaskAssignments
            .Where(x => x.EmployeeId == employeeId)
            .Where(x => x.Task.IsActive)
            .Select(x => x.Task.ProjectId)
            .Distinct()
            .ToListAsync();

        var projects = await _db.Projects
            .Where(x => x.IsActive && projectIds.Contains(x.Id))
            .ToListAsync();

        var result = new List<OvertimeProjectDto>();//empty dto to hold specific fields from the project object 

        foreach (var pro in projects)
        {
            result.Add(new OvertimeProjectDto(
                pro.Id,
                pro.Name
            ));
        }

        return result;
    }

    private int CalculateNumberOfDays(DateOnly startDate, DateOnly endDate)
    {
        return  endDate.DayNumber - startDate.DayNumber + 1;
    }
    private int CalculateDailyMinutes(TimeOnly startTime, TimeOnly endTime)
    {
          int startMinutes = startTime.Hour * 60 + startTime.Minute;

         int endMinutes = endTime.Hour * 60 + endTime.Minute;

    return endMinutes - startMinutes;}


// cuz we store only minutes in the DB 

    private int CalculateTotalMinutes(SaveOvertimeRequestDto request)
{
    int numberOfDays = CalculateNumberOfDays(
        request.StartDate,
        request.EndDate
    );

    int dailyMinutes = CalculateDailyMinutes(
        request.StartTime,
        request.EndTime
    );

    return numberOfDays * dailyMinutes;
}
private async Task ValidateOvertimeRequestAsync(
    int employeeId,
    SaveOvertimeRequestDto request)
{
    if (request.OvertimeType is not ("Normal" or "Project"))
    {
        throw new BusinessException("Overtime type must be Normal or Project.");
    }

    if (request.OvertimeType == "Normal" && request.ProjectId is not null)
    {
        throw new BusinessException("Normal overtime cannot specify a project.");
    }

    if (request.StartDate == default || request.EndDate == default)
    {
        throw new BusinessException("Start date and end date are required.");
    }

    if (request.EndDate < request.StartDate)
    {
        throw new BusinessException(
            "End date cannot be before start date."
        );
    }

    if (request.EndTime <= request.StartTime)
    {
        throw new BusinessException(
            "End time must be after start time."
        );
    }

    DateTime overtimeEnd = request.EndDate.ToDateTime(request.EndTime);
    DateTime currentTime = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, OvertimeTimeZone);
    if (overtimeEnd > currentTime)
    {
        throw new BusinessException(
            "You cannot submit an overtime request before the overtime period has ended."
        );
    }

    int dailyMinutes = CalculateDailyMinutes(
        request.StartTime,
        request.EndTime
    );

    if (dailyMinutes <= 0)
    {
        throw new BusinessException(
            "Overtime duration must be greater than zero."
        );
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

    if (request.OvertimeType == "Project")
    {
        if (request.ProjectId is not int projectId || projectId <= 0)
        {
            throw new BusinessException("Please select a valid project.");
        }

        var projects = await GetAssignedProjectsAsync(employeeId);
        if (!projects.Any(project => project.Id == projectId))
        {
            throw new BusinessException("You are not assigned to the selected project.");
        }
    }
}
private async Task ValidateExistingRequestsAsync(
    int employeeId,
    SaveOvertimeRequestDto request)
{
    bool hasOverlap = await _db.OvertimeRequests.AnyAsync(existing =>
        existing.EmployeeId == employeeId &&
        existing.Status != "Rejected" &&

        // Check overlapping dates.
        existing.StartDate <= request.EndDate &&
        existing.EndDate >= request.StartDate &&

        // Check overlapping times.
        existing.StartTime < request.EndTime &&
        existing.EndTime > request.StartTime
    );

    if (hasOverlap)
    {
        throw new BusinessException(
            "An overtime request already exists for the selected date and time period.");
    }
}
public async Task<int> SubmitOvertimeRequestAsync(
    int employeeId,
    SaveOvertimeRequestDto request)
{
    await ValidateOvertimeRequestAsync(employeeId, request);

    // Lock the employee row until the overlap check and insert both finish.
    await using var transaction = await _db.Database.BeginTransactionAsync();//begin an trannsaction settion
    await _db.Database.ExecuteSqlInterpolatedAsync(
        $"SELECT Id FROM dbo.Users WITH (UPDLOCK, HOLDLOCK) WHERE Id = {employeeId}");
        /*UPDLOCK : Requests an update lock on the matching database record.
            HOLDLOCK : Applies serializable locking semantics to this table reference, keeping the relevant locks until the transaction finishes.*/


    await ValidateExistingRequestsAsync(employeeId, request);

    // Calculate the total overtime duration.
    int totalMinutes = CalculateTotalMinutes(request);

    // Create a new overtime request entity.
    var overtimeRequest = new OvertimeRequest
    {
        EmployeeId = employeeId,
        OvertimeType = request.OvertimeType,
        ProjectId = request.ProjectId,
        StartDate = request.StartDate,
        EndDate = request.EndDate,
        StartTime = request.StartTime,
        EndTime = request.EndTime,
        TotalMinutes = totalMinutes,
        Reason = request.Reason.Trim(),
        Status = "Submitted",
        SubmittedAt = DateTime.UtcNow
    };

    // Add the new request to the database context.
    _db.OvertimeRequests.Add(overtimeRequest);

    // Save the changes to the database.
    await _db.SaveChangesAsync();
    await transaction.CommitAsync();

    // Return the generated request ID.
    return overtimeRequest.Id;
}

//================= manager side =============
public async Task<List<OvertimeRequestDto>> GetManagerRequestsAsync(int managerId)
{
    var employeeIds = await _employeeDirectory.GetTeamEmployeeIds(managerId);

    return await _db.OvertimeRequests
        .Where(request => employeeIds.Contains(request.EmployeeId))
        .Join(
            _db.Users,
            request => request.EmployeeId,
            employee => employee.Id,
            (request, employee) => new { request, employee })
        .OrderByDescending(row => row.request.SubmittedAt)
        .ThenByDescending(row => row.request.Id)
        .Select(row => new OvertimeRequestDto(
                row.request.Id,
                row.request.EmployeeId,
                row.employee.FullName,
                row.employee.Department == null
                    ? string.Empty
                    : row.employee.Department.Name,
                row.request.OvertimeType,
                row.request.ProjectId,
                row.request.Project == null
                    ? null
                    : row.request.Project.Name,
                row.request.StartDate,
                row.request.EndDate,
                row.request.StartTime,
                row.request.EndTime,
                row.request.TotalMinutes,
                row.request.Reason,
                row.request.Status,
                row.request.SubmittedAt,
                row.request.ReviewedBy,
                row.request.ReviewedAt,
                row.request.CompensationType,
                row.request.RejectionReason))
        .ToListAsync();
}

public Task<int> ApproveOvertimeRequestsAsync(
    int managerId,
    IReadOnlyCollection<int>? requestIds,
    string? compensationType)
{
    if (compensationType is not ("Paid" or "TimeOff"))
    {
        throw new BusinessException("Select Paid or TimeOff as the compensation type.");
    }

    return ReviewOvertimeRequestsAsync(managerId, requestIds?.Distinct()
        .Select(id => new OvertimeDecisionDto(id, compensationType, null)).ToArray());
}

public Task<int> RejectOvertimeRequestsAsync(
    int managerId,
    IReadOnlyCollection<int>? requestIds,
    string? rejectionReason)
{
    if (string.IsNullOrWhiteSpace(rejectionReason))
    {
        throw new BusinessException("Please provide a reason for rejection.");
    }

    if (rejectionReason.Trim().Length > 500)
    {
        throw new BusinessException("The rejection reason cannot exceed 500 characters.");
    }

    return ReviewOvertimeRequestsAsync(managerId, requestIds?.Distinct()
        .Select(id => new OvertimeDecisionDto(id, "Reject", rejectionReason)).ToArray());
}

public async Task<int> ReviewOvertimeRequestsAsync(
    int managerId,
    IReadOnlyCollection<OvertimeDecisionDto?>? decisions)
{
    if (decisions == null || decisions.Count == 0)
    {
        throw new BusinessException("Please select at least one overtime request.");
    }

    var decisionsById = new Dictionary<int, OvertimeDecisionDto>();
    foreach (var decision in decisions)
    {
        if (decision == null || decision.RequestId <= 0)
        {
            throw new BusinessException("Invalid overtime request ID.");
        }

        if (!decisionsById.TryAdd(decision.RequestId, decision))
        {
            throw new BusinessException("Each overtime request can only have one decision.");
        }

        if (decision.Action is not ("Paid" or "TimeOff" or "Reject"))
        {
            throw new BusinessException("Select Paid, Time Off or Reject for each request.");
        }

        if (decision.Action == "Reject")
        {
            if (string.IsNullOrWhiteSpace(decision.RejectionReason))
            {
                throw new BusinessException("Please provide a reason for rejection.");
            }

            if (decision.RejectionReason.Trim().Length > 500)
            {
                throw new BusinessException("The rejection reason cannot exceed 500 characters.");
            }
        }
        else if (!string.IsNullOrWhiteSpace(decision.RejectionReason))
        {
            throw new BusinessException("Approved requests cannot include a rejection reason.");
        }
    }

    // Check the whole batch and save it in one transaction.
    await using var transaction = await _db.Database.BeginTransactionAsync(
        System.Data.IsolationLevel.Serializable);

    var employeeIds = await _employeeDirectory.GetTeamEmployeeIds(managerId);
    var requestIds = decisionsById.Keys.ToArray();
    var requests = await _db.OvertimeRequests
        .Where(request => requestIds.Contains(request.Id) && employeeIds.Contains(request.EmployeeId))
        .ToListAsync();

    if (requests.Count != requestIds.Length)
    {
        throw new UnauthorizedAccessException("One or more selected requests are unavailable to you.");
    }

    if (requests.Any(request => request.Status != "Submitted"))
    {
        throw new BusinessException("Only submitted overtime requests can be reviewed.");
    }

    var reviewedAt = DateTime.UtcNow;
    foreach (var request in requests)
    {
        var decision = decisionsById[request.Id];
        bool rejected = decision.Action == "Reject";
        request.Status = rejected ? "Rejected" : "Approved";
        request.CompensationType = rejected ? null : decision.Action;
        request.RejectionReason = rejected ? decision.RejectionReason!.Trim() : null;
        request.ReviewedBy = managerId;
        request.ReviewedAt = reviewedAt;
    }

    await _db.SaveChangesAsync();
    await transaction.CommitAsync();
    return requests.Count;
}
}
