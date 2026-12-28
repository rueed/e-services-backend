namespace PerformanceApi.Dtos;

// body of POST / PUT api/performance-years
public class PerformanceYearDto
{
    public string Name { get; set; } = string.Empty;
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
}
