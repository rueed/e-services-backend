using System.ComponentModel.DataAnnotations;
using System.Globalization;

namespace PerformanceApi.Dtos;

public record PagedResult<T>(List<T> Items, int TotalCount, int PageNumber, int PageSize);

// Project choices cover the authorized list, including projects on other pages.
public record OvertimePage(List<OvertimeRequestDto> Items, int TotalCount, int PageNumber,
    int PageSize, List<OvertimeProjectDto> Projects)
    : PagedResult<OvertimeRequestDto>(Items, TotalCount, PageNumber, PageSize);

public class OvertimeFilters : IValidatableObject
{
    [Range(1, int.MaxValue)]
    public int PageNumber { get; set; } = 1;
    [Range(1, 50)]
    public int PageSize { get; set; } = 10;
    public string? Month { get; set; }
    public int? ProjectId { get; set; }
    public string? Status { get; set; }
    public string? OvertimeType { get; set; }
    public string? Email { get; set; }
    public bool OldestFirst { get; set; }

    private static DateTime CurrentMonth()
    {
        var now = TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTime.UtcNow, "Asia/Amman");
        return new DateTime(now.Year, now.Month, 1);
    }

    public DateTime MonthStart() => Month == null
        ? CurrentMonth()
        : DateTime.ParseExact(Month, "yyyy-MM", CultureInfo.InvariantCulture);

    public IEnumerable<ValidationResult> Validate(ValidationContext context)
    {
        if (Month != null && (!DateTime.TryParseExact(Month, "yyyy-MM", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var month) || month > CurrentMonth()))
            yield return new ValidationResult("Use yyyy-MM for the current or an earlier month.", [nameof(Month)]);
    }
}

public record SeenApprovals(int[] Submissions, int[] FollowUp,
    OvertimeFilters? SubmissionsFilters = null, OvertimeFilters? FollowUpFilters = null,
    OvertimeFilters? EmployeesFilters = null, OvertimeFilters? ProjectFilters = null);

public record OvertimeNotificationCountsDto(int MySubmissions, int Employees, int FollowUp, int ProjectRequests);

public record SaveOvertimeRequestDto(
    string OvertimeType,
    int? ProjectId,
    DateTime StartDateTime,
    DateTime EndDateTime,
    string Reason
);

public record ResubmitOvertimeRequestDto(
    DateTime StartDateTime,
    DateTime EndDateTime,
    string Reason
);

public record OvertimeRequestDto(
    int Id,
    int EmployeeId,
    string EmployeeName,
    string DepartmentName,
    string OvertimeType,
    int? ProjectId,
    string? ProjectName,
    DateTime StartDateTime,
    DateTime EndDateTime,
    int TotalMinutes,
    string Reason,
    string Status,
    DateTime SubmittedAt,
    int? ReviewedBy,
    DateTime? ReviewedAt,
    string? CompensationType,
    string? RejectionReason,
    string? EmployeeEmail = null,
    bool IsLegacy = false
);

public record ProjectOvertimeTotalDto(
    int ProjectId,
    string ProjectName,
    long TotalMinutes
);

public record OvertimeProjectDto(
    int Id,
    string Name
);

public record OvertimeEmployeeDto(
    int EmployeeId,
    string EmployeeName,
    string DepartmentName
);

public record ApproveOvertimeRequestsDto(
    IReadOnlyCollection<int>? RequestIds,
    string? CompensationType
);

public record RejectOvertimeRequestsDto(
    IReadOnlyCollection<int>? RequestIds,
    string? RejectionReason
);

public record OvertimeDecisionDto(
    int RequestId,
    string? Action,// will be changed as : return to emp and approve 
    string? ReturnReason
);

public record ReviewOvertimeRequestsDto(
    IReadOnlyCollection<OvertimeDecisionDto?>? Decisions
);



public record OvertimeHistoryEventDto(
    int Id,
    int OvertimeRequestId,
    PerformanceApi.Models.OvertimeHistoryAction Action,
    int ActorId,
    string ActorName,
    string ActorPosition,
    string? PreviousStatus,
    string NewStatus,
    string? PreviousCompensationType,
    string? CompensationType,
    string? ReturnReason,
    DateTime ActionAtUtc
);

public record ProjectOvertimeReviewDto(
    IReadOnlyCollection<ProjectOvertimeDecisionDto?>? Decisions
);

public record ProjectOvertimeDecisionDto(
    int RequestId,
    string? Action,
    string? ReturnReason,
    DateTime? ExpectedReviewedAt
);