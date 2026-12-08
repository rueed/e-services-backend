using Microsoft.EntityFrameworkCore;
using PerformanceApi.Data;
using PerformanceApi.Models;
using PerformanceApi.Dtos;
using TimeSheetSystem.Exceptions;

namespace PerformanceApi.Services;

public class OvertimeService
{
    private readonly AppDbContext _db;

    // Constructor dependency injection.
    public OvertimeService(AppDbContext db)
    {
        _db = db;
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

        foreach (var project in projects)
        {
            result.Add(new OvertimeProjectDto(
                project.Id,
                project.Name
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
    // Validate the project.
    if (request.ProjectId <= 0)
    {
        throw new BusinessException("Please select a valid project.");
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

    // if (dailyMinutes > 480)
    // {
    //     throw new BusinessException(
    //         "Overtime cannot exceed 8 hours per day."
    //     );
    // }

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

    // Check whether the project is assigned to the employee.
    var projects = await GetAssignedProjectsAsync(employeeId);

    bool isProjectAssigned = false;
    foreach (var project in projects)
    {
         if (project.Id == request.ProjectId)
    {
        isProjectAssigned = true;
        break;
    }

    }


    if (!isProjectAssigned)
    {
        throw new BusinessException(
            "You are not assigned to the selected project."
        );
    }
}
private async Task ValidateExistingRequestsAsync(
    int employeeId,
    SaveOvertimeRequestDto request)
{
    bool hasExistingRequest = await _db.OvertimeRequests
        .AnyAsync(submittedRequest =>
            submittedRequest.EmployeeId == employeeId &&
            submittedRequest.Status != "Rejected" &&
            submittedRequest.StartDate <= request.EndDate &&
            submittedRequest.EndDate >= request.StartDate
        );

    if (hasExistingRequest)
    {
        throw new BusinessException(
            "You already have an overtime request covering these dates."
        );
    }
}
public async Task<int> SubmitOvertimeRequestAsync(
    int employeeId,
    SaveOvertimeRequestDto request)
{
    await ValidateOvertimeRequestAsync(employeeId, request);

    // Lock the employee row until the overlap check and insert both finish.
    await using var transaction = await _db.Database.BeginTransactionAsync();
    await _db.Database.ExecuteSqlInterpolatedAsync(
        $"SELECT Id FROM dbo.Users WITH (UPDLOCK, HOLDLOCK) WHERE Id = {employeeId}");

    await ValidateExistingRequestsAsync(employeeId, request);

    // Calculate the total overtime duration.
    int totalMinutes = CalculateTotalMinutes(request);

    // Create a new overtime request entity.
    var overtimeRequest = new OvertimeRequest
    {
        EmployeeId = employeeId,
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


}