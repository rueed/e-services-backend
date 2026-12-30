namespace PerformanceApi.Models;

// The evaluation deadline emails (EvaluationDeadlineWorker): which reminder went to whom.
public enum EvaluationNoticeKind
{
    Self3,     // employee: 3 days before the self-assessment window closes
    Self1,     // employee: 1 day before
    Manager3,  // manager (one email per team): 3 days before the manager window closes
    Manager1,  // manager: 1 day before
    HrOverdue, // HR: the manager window closed with ratings still missing
}

// One row per (year, employee, kind), so each reminder is sent once, even after a restart.
// For manager and HR emails the row is per employee listed in the email.
public class EvaluationNotice
{
    public int Id { get; set; }
    public int PerformanceYearId { get; set; }
    public string EmployeeCode { get; set; } = string.Empty;
    public EvaluationNoticeKind Kind { get; set; }
    public DateTime SentAt { get; set; }
}
