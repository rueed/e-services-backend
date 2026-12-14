namespace PerformanceApi.Models;

public class Objective //every class in EF is a table in the database
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
    public int Progress { get; set; }
    public ObjectiveStatus Status { get; set; } = ObjectiveStatus.Draft;
    public string? RejectionReason { get; set; }
    public int? ReviewedByUserId { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public int? SelfRating { get; set; }      
    public int? ManagerRating { get; set; }    
    public bool? ManagerAccepted { get; set; }
    public string? ManagerComment { get; set; }
    public string? EmployeeReviewMessage { get; set; }

    public EvaluationStatus EvaluationStatus { get; set; } = EvaluationStatus.NotRated;

}