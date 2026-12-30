namespace PerformanceApi.Dtos;

public class CreateObjectiveDto
{
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
    // percent, 1-100 (required)
    public int? Weight { get; set; }
}
