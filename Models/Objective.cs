using System.Text.Json.Serialization;

namespace PerformanceApi.Models;

public class Objective //every class in EF is a table in the database
{
    public int Id { get; set; }
    // the employee who owns the objective (FK to Users.EmployeeCode)
    public string EmployeeCode { get; set; } = string.Empty;
    // the performance year (FK to PerformanceYears) and the version inside that year (1, 2, 3, ...)
    public int PerformanceYearId { get; set; }
    public int Version { get; set; } = 1;
    // how much this objective counts, in percent (1-100). The objectives sent together for
    // approval can't add up to more than 100%. Null on objectives made before weights existed.
    public int? Weight { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
    public int Progress { get; set; }
    public ObjectiveStatus Status { get; set; } = ObjectiveStatus.Draft;
    public string? RejectionReason { get; set; }
    // the manager who approved / rejected it (FK to Users.EmployeeCode)
    public string? ReviewedByEmployeeCode { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public int? SelfRating { get; set; }      
    public int? ManagerRating { get; set; }    
    public bool? ManagerAccepted { get; set; }
    public string? ManagerComment { get; set; }
    public string? EmployeeReviewMessage { get; set; }
    // the manager's latest answer to a review request, once the rating is final
    public string? ManagerReply { get; set; }

    public EvaluationStatus EvaluationStatus { get; set; } = EvaluationStatus.NotRated;

    // the employee did not self-rate before the self-assessment deadline, so the manager rated
    // this objective alone (EvaluationWindows)
    public bool SelfRatingMissed { get; set; }

    // never serialized: a loaded User would otherwise leak into API responses
    [JsonIgnore] public User? User { get; set; }
    [JsonIgnore] public User? ReviewedBy { get; set; }
    [JsonIgnore] public PerformanceYear? PerformanceYear { get; set; }

}