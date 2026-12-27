namespace PerformanceApi.Models;

// One worked day of a continuous overtime request.
public class OvertimePeriodEntry
{
    public int Id { get; set; }
    public int OvertimeRequestId { get; set; }
    public OvertimeRequest OvertimeRequest { get; set; } = null!;
    public int OvertimePeriodId { get; set; }
    public OvertimePeriod OvertimePeriod { get; set; } = null!;
    public DateOnly WorkedDate { get; set; }
    public int Minutes { get; set; }
}
