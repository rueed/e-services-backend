using System.Text.Json.Serialization;

namespace PerformanceApi.Models;

public class HistoryEntry
{
    public int Id { get; set; }

    // whose timeline this belongs to (the employee who owns the objective), FK to Users.EmployeeCode
    public string EmployeeCode { get; set; } = string.Empty;

    // the objective this step is about, FK to Objectives.Id (optional, Restrict)
    public int? ObjectiveId { get; set; }

    // snapshot of the title at the time, so it still reads the same after the
    // objective is edited (an objective with history cannot be deleted)
    public string? ObjectiveTitle { get; set; }

    public HistoryAction Action { get; set; }

    // who actually performed the action (the employee themself, or their manager), FK to Users.EmployeeCode
    public string ActorEmployeeCode { get; set; } = string.Empty;

    // the comment / rejection reason / review message attached to this action, if any
    public string? Note { get; set; }

    public DateTime CreatedAt { get; set; }

    [JsonIgnore] public User? User { get; set; }
    [JsonIgnore] public User? Actor { get; set; }
    [JsonIgnore] public Objective? Objective { get; set; }
}
