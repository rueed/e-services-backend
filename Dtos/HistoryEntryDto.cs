namespace PerformanceApi.Dtos;

public class HistoryEntryDto
{
    public int Id { get; set; }
    public DateTime CreatedAt { get; set; }
    public string Action { get; set; } = string.Empty;
    public string? ObjectiveTitle { get; set; }
    public string ActorName { get; set; } = string.Empty;
    public bool ActorIsSelf { get; set; }
    public string? Note { get; set; }
    // the objective's performance year and version (null for entries without an objective)
    public string? YearName { get; set; }
    public int? Version { get; set; }
    // the objective's current weight in percent (null: no weight, or no objective)
    public int? Weight { get; set; }
}