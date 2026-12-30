namespace PerformanceApi.Models;

// A performance year set up by HR (Settings > Year Setup). The year whose dates contain
// today is the current one: employees write their objectives for it. Years never overlap.
public class PerformanceYear
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty; // e.g. "2027"
    public DateTime StartDate { get; set; }          // date only
    public DateTime EndDate { get; set; }            // date only, inclusive
    public DateTime CreatedAt { get; set; }

    // Assessment windows (Settings > Assessment Setup), all inside the year's dates, date only,
    // inclusive. Null until HR sets them: no assessment happens in that year before that.
    public DateTime? SelfAssessmentStart { get; set; }
    public DateTime? SelfAssessmentEnd { get; set; }
    public DateTime? ManagerAssessmentStart { get; set; }
    public DateTime? ManagerAssessmentEnd { get; set; }
}
