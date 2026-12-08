namespace TimeSheetSystem.Dtos
{
    // =====================================================
    // Responses (what React receives)
    // =====================================================

    public record TaskDto(
        int Id,
        int ProjectId,
        string ProjectName,
        int Minutes);

    public record DayHistoryDto(
        int Id,
        DateOnly WorkDate,
        int TotalMinutes,
        List<TaskDto> Tasks);

    public record WeekHistoryDto(
        DateOnly WeekStartDate,
        string Status,
        DateTime? SubmittedAt,
        DateTime? ReviewedAt,
        int TotalMinutes,
        List<DayHistoryDto> Days);

    public record WeekCellDto(
        int EntryId,
        DateOnly WorkDate,
        int Minutes);

    public record WeekRowDto(
        int ProjectId,
        string ProjectName,
        List<WeekCellDto> Cells);

    public record WeekDto(
        DateOnly WeekStartDate,
        string Status,
        int TotalMinutes,
        List<WeekRowDto> Rows);

    public record SubmittedWeekDto(
        int EmployeeId,
        DateOnly WeekStartDate,
        string Status,
        DateTime? SubmittedAt,
        int TotalMinutes);

    public record EmployeeDto(
        int Id,
        string Name);

    public record ManagerDto(
        int Id,
        string Name);

    public record MyTaskDto(
        int Id,
        string Name,
        string Description,
        DateOnly StartDate,
        DateOnly EndDate,
        bool IsEnded,
        bool IsAdded);

    public record TaskListItem(
        int Id,
        string Name,
        string Description,
        DateOnly StartDate,
        DateOnly EndDate,
        bool IsEnded,
        int? ProjectId,
        string ProjectName,
        int? CreatedByManagerId,
        string? CreatedByName,
        bool IsActive,
        bool CanManage);
//============================================================




    public record ProjectListItem(
        int Id,
        string Name,
        string Description,
        decimal TotalHours,
        bool IsActive,
        DateOnly? StartDate,
        DateOnly? EndDate);


    // =====================================================
    // Requests (what React sends)
    // =====================================================

    // My Tasks

    public record AddEntryRequest(
        int TaskId,
        DateOnly WorkDate);

    public record EntryTimeDto(
        int EntryId,
        int Hours,
        int Minutes);

    public record SaveDayRequest(
        DateOnly WorkDate,
        List<EntryTimeDto> Entries);

    public record SubmitWeekRequest(
        DateOnly WeekStart);


    // Manager side

    public record CreateTaskRequest(
        string Name,
        string? Description,
        DateOnly StartDate,
        DateOnly EndDate,
        int ProjectId);

    public record AssignTaskRequest(
        List<int> EmployeeIds);

    public record ReviewRequest(
        int EmployeeId,
        DateOnly WeekStart);


    // Project Manager side

    public record CreateProjectRequest(
        string Name,
        string Description,
        decimal TotalHours,
        DateOnly StartDate,
        DateOnly EndDate);

    public record AssignProjectRequest(
        List<int> ManagerIds);
}