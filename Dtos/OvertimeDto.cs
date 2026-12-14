using System.Text.Json.Serialization;

namespace PerformanceApi.Dtos;

public record SaveOvertimeRequestDto(
    string OvertimeType,
    int? ProjectId,
    DateOnly StartDate,
    DateOnly EndDate,
    [property: JsonRequired] TimeOnly StartTime,
    [property: JsonRequired] TimeOnly EndTime,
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
    DateOnly StartDate,
    DateOnly EndDate,
    TimeOnly StartTime,
    TimeOnly EndTime,
    int TotalMinutes,
    string Reason,
    string Status,
    DateTime SubmittedAt,
    int? ReviewedBy,
    DateTime? ReviewedAt,
    string? CompensationType,
    string? RejectionReason
);

// Project information used to populate the project dropdown.
public record OvertimeProjectDto(
    int Id,
    string Name
);

// Information about the authenticated employee.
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

public record ReviewOvertimeRequestsDto(IReadOnlyCollection<OvertimeDecisionDto?>? Decisions);

public record OvertimeDecisionDto(int RequestId, string? Action, string? RejectionReason);
