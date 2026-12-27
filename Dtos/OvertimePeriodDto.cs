namespace PerformanceApi.Dtos;

public record SaveOvertimePeriodDto(
    int DepartmentId,
    DateOnly StartDate,
    DateOnly EndDate,
    int AllocatedMinutes
);

public record OvertimePeriodDto(
    int Id,
    int DepartmentId,
    string DepartmentName,
    DateOnly StartDate,
    DateOnly EndDate,
    string Status,
    int AllocatedMinutes,
    long UsedMinutes,
    long ReservedMinutes,
    DateTime CreatedAt,
    DateTime? UpdatedAt
)
{
    public long AvailableMinutes => AllocatedMinutes - UsedMinutes - ReservedMinutes;

    public DateTime LastUpdated => UpdatedAt ?? CreatedAt;
}

public record UpdatePeriodIntervalDto(
    DateOnly StartDate,
    DateOnly EndDate
);