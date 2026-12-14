namespace PerformanceApi.Models;

public class HistoryEntry
{
    public int Id { get; set; }

    // whose timeline this belongs to (the employee who owns the objective)
    public int UserId { get; set; }

    public int? ObjectiveId { get; set; }

    // snapshot of the title at the time, so it still reads fine even if the
    // objective is later edited (or, in theory, removed)
    public string? ObjectiveTitle { get; set; }

    public HistoryAction Action { get; set; }

    // who actually performed the action (the employee themself, or their manager)
    public int ActorUserId { get; set; }

    // the comment / rejection reason / review message attached to this action, if any
    public string? Note { get; set; }

    public DateTime CreatedAt { get; set; }
}
