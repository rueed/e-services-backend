using System.Text.Json.Serialization;

namespace PerformanceApi.Models;

public enum EmailLogStatus
{
    Sent,
    Failed,
}

// One row per Performance email attempt (sent or failed). Append-only, like AuditLogs.
public class EmailLog
{
    public long Id { get; set; }

    // who the email was for (FK to Users.EmployeeCode); null when nobody could be found,
    // e.g. the employee has no manager
    public string? RecipientEmployeeCode { get; set; }

    // the address used at the time (a snapshot: the user's email may change later)
    public string RecipientEmail { get; set; } = string.Empty;

    public string Subject { get; set; } = string.Empty;

    // which hand-off triggered it, e.g. "ObjectivesSubmitted" (PerformanceEmailKind)
    public string RelatedAction { get; set; } = string.Empty;

    public EmailLogStatus Status { get; set; }

    // why it failed, without addresses or raw server responses
    public string? ErrorMessage { get; set; }

    // when the attempt was made (UTC)
    public DateTime SentAt { get; set; }

    [JsonIgnore] public User? Recipient { get; set; }
}
