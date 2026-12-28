using System.Text.Json.Serialization;

namespace PerformanceApi.Models;

public class Objective //every class in EF is a table in the database
{
    public int Id { get; set; }
    // the employee who owns the objective (FK to Users.EmployeeCode)
    public string EmployeeCode { get; set; } = string.Empty;
    // the performance year (FK to PerformanceYears) and the version inside that year (1 or 2)
    public int PerformanceYearId { get; set; }
    public int Version { get; set; } = 1;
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

    // never serialized: a loaded User would otherwise leak into API responses
    [JsonIgnore] public User? User { get; set; }
    [JsonIgnore] public User? ReviewedBy { get; set; }
    [JsonIgnore] public PerformanceYear? PerformanceYear { get; set; }

}