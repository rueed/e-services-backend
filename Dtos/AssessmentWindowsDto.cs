namespace PerformanceApi.Dtos;

// PUT api/performance-years/{id}/assessment-windows (Settings > Assessment Setup).
// All four dates, or none (clears the windows).
public class AssessmentWindowsDto
{
    public DateTime? SelfAssessmentStart { get; set; }
    public DateTime? SelfAssessmentEnd { get; set; }
    public DateTime? ManagerAssessmentStart { get; set; }
    public DateTime? ManagerAssessmentEnd { get; set; }
}
