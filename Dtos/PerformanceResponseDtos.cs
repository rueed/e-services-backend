using System.Linq.Expressions;
using PerformanceApi.Models;

namespace PerformanceApi.Dtos;

// What the API returns for an objective. The table links people by EmployeeCode;
// UserId / ReviewedByUserId are still sent (read through the User relationship)
// because the frontend matches objectives to employees by their numeric id.
public class ObjectiveDto
{
    public int Id { get; set; }
    public string EmployeeCode { get; set; } = string.Empty;
    public int UserId { get; set; }
    public int PerformanceYearId { get; set; }
    public string YearName { get; set; } = string.Empty;
    public int Version { get; set; }
    public int? Weight { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
    public int Progress { get; set; }
    public ObjectiveStatus Status { get; set; }
    public string? RejectionReason { get; set; }
    public string? ReviewedByEmployeeCode { get; set; }
    public int? ReviewedByUserId { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public int? SelfRating { get; set; }
    public int? ManagerRating { get; set; }
    public bool? ManagerAccepted { get; set; }
    public string? ManagerComment { get; set; }
    public string? EmployeeReviewMessage { get; set; }
    public string? ManagerReply { get; set; }
    public EvaluationStatus EvaluationStatus { get; set; }
    public bool SelfRatingMissed { get; set; }

    // Used inside EF queries, so it runs as one SQL statement with the Users join.
    public static readonly Expression<Func<Objective, ObjectiveDto>> Projection = o => new ObjectiveDto
    {
        Id = o.Id,
        EmployeeCode = o.EmployeeCode,
        UserId = o.User!.Id,
        PerformanceYearId = o.PerformanceYearId,
        YearName = o.PerformanceYear!.Name,
        Version = o.Version,
        Weight = o.Weight,
        Title = o.Title,
        Description = o.Description,
        StartDate = o.StartDate,
        EndDate = o.EndDate,
        Progress = o.Progress,
        Status = o.Status,
        RejectionReason = o.RejectionReason,
        ReviewedByEmployeeCode = o.ReviewedByEmployeeCode,
        ReviewedByUserId = o.ReviewedBy == null ? null : o.ReviewedBy.Id,
        CreatedAt = o.CreatedAt,
        UpdatedAt = o.UpdatedAt,
        SelfRating = o.SelfRating,
        ManagerRating = o.ManagerRating,
        ManagerAccepted = o.ManagerAccepted,
        ManagerComment = o.ManagerComment,
        EmployeeReviewMessage = o.EmployeeReviewMessage,
        ManagerReply = o.ManagerReply,
        EvaluationStatus = o.EvaluationStatus,
        SelfRatingMissed = o.SelfRatingMissed,
    };
}
