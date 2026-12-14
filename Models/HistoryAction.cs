namespace PerformanceApi.Models;

public enum HistoryAction
{
    Created,
    Submitted,
    Approved,
    Rejected,
    SelfRated,
    ManagerApproved,
    ManagerReEvaluated,
    EmployeeSignedOff,
    EmployeeRequestedReview
}