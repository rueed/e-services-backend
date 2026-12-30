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
    EmployeeRequestedReview,
    ManagerReplied, // the manager answered a review request; the rating did not change
    ManagerRatedAlone // no self-rating before the self-assessment deadline; the manager rated alone
}