namespace PerformanceApi.Models;

public class OvertimePeriod
{
    public int Id { get; set; }
    public int DepartmentId { get; set; }
    public Department Department { get; set; } = null!;
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    public int AllocatedMinutes { get; set; }
    public int CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedAt { get; set; }
    public ICollection<OvertimePeriodEntry> Entries { get; set; } = new List<OvertimePeriodEntry>();
}
