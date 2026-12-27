using Microsoft.EntityFrameworkCore;
using PerformanceApi.Data;
using PerformanceApi.Dtos;
using PerformanceApi.Models;
using TimeSheetSystem.Exceptions;
using TimeSheetSystem.Services;

namespace PerformanceApi.Services;

public class ManagerOvertimeService
{
    private readonly AppDbContext _db;
    private readonly IEmployeeDirectory _employeeDirectory;
    private readonly OvertimePeriodService _periodService;

    public ManagerOvertimeService(AppDbContext db, IEmployeeDirectory employeeDirectory, OvertimePeriodService periodService)
    {
        _db = db;
        _employeeDirectory = employeeDirectory;
        _periodService = periodService;
    }

    public async Task<(int Employees, int FollowUp)> GetActionCountsAsync(
        int managerId, DateTime? followUpSeen, int[] readIds,
        OvertimeFilters? employeesFilters = null, OvertimeFilters? followUpFilters = null)
    {
        var employeeIds = await _employeeDirectory.GetTeamEmployeeIds(managerId);
        var teamRequests = _db.OvertimeRequests.Where(request => employeeIds.Contains(request.EmployeeId));

        var employees = await OvertimeQueries.ForNotifications(_db, teamRequests,
            employeesFilters, OvertimeQueries.ListView.Manager).CountAsync(request => request.Status == "Submitted");
        var followUp = await OvertimeQueries.ForNotifications(_db, teamRequests,
            followUpFilters, OvertimeQueries.ListView.FollowUp).CountAsync(request =>
            request.OvertimeType == "Project" &&
            (request.Status == "ReturnedByProjectManager" ||
             (request.Status == "Approved" && !EF.Parameter(readIds).Contains(request.Id) &&
              request.ReviewedAt > (followUpSeen ?? DateTime.MinValue))));
        return (employees, followUp);
    }

    public async Task<OvertimeRequestList> GetManagerRequestsAsync(int managerId, OvertimeFilters filters)
    {
        var employeeIds = await _employeeDirectory.GetTeamEmployeeIds(managerId);

        var requests = _db.OvertimeRequests.Where(request =>
            request.Status == "Submitted" && employeeIds.Contains(request.EmployeeId));
        return await OvertimeQueries.ListAsync(_db, requests, filters, OvertimeQueries.ListView.Manager);
    }

    public async Task<OvertimeRequestList> GetManagerFollowUpAsync(int managerId, OvertimeFilters filters)
    {
        var employeeIds = await _employeeDirectory.GetTeamEmployeeIds(managerId);
        var requests = _db.OvertimeRequests.Where(request =>
            employeeIds.Contains(request.EmployeeId) &&
            request.OvertimeType == "Project" &&
            (request.Status == "ReturnedByProjectManager" || request.Status == "ApprovedByManager" ||
             request.Status == "Approved"));

        return await OvertimeQueries.ListAsync(_db, requests, filters, OvertimeQueries.ListView.FollowUp);
    }

    public async Task<List<OvertimeHistoryEventDto>?> GetManagerRequestHistoryAsync(int managerId, int requestId)
    {
        var employeeIds = await _employeeDirectory.GetTeamEmployeeIds(managerId);
        var requests = _db.OvertimeRequests.Where(request =>
            request.Id == requestId && employeeIds.Contains(request.EmployeeId) &&
            (request.Status == "Submitted" || request.Status == "ReturnedByProjectManager" ||
             request.Status == "ApprovedByManager" || request.Status == "ReturnedByManager" ||
             request.Status == "Approved" || request.Status == "Rejected"));
        return await OvertimeQueries.GetRequestHistoryAsync(_db, requests);
    }

    public Task<int> ApproveOvertimeRequestsAsync(
        int managerId,
        IReadOnlyCollection<int>? requestIds,
        string? compensationType)
    {
        if (compensationType is not ("Paid" or "TimeOff"))
        {
            throw new BusinessException("Select Paid or TimeOff as the compensation type.");
        }

        return ReviewOvertimeRequestsAsync(managerId, requestIds?.Distinct()
            .Select(id => new OvertimeDecisionDto(id, compensationType, null)).ToArray(), requiredStatus: null);
    }

    public Task<int> RejectOvertimeRequestsAsync(
        int managerId,
        IReadOnlyCollection<int>? requestIds,
        string? rejectionReason)
    {
        return ReviewOvertimeRequestsAsync(managerId, requestIds?.Distinct()
            .Select(id => new OvertimeDecisionDto(id, "Return", rejectionReason)).ToArray());
    }

    public async Task<int> ReviewOvertimeRequestsAsync(
        int managerId,
        IReadOnlyCollection<OvertimeDecisionDto?>? decisions,
        string? requiredStatus = "Submitted")
    {
        if (decisions == null || decisions.Count == 0)
        {
            throw new BusinessException("Please select at least one overtime request.");
        }

        var decisionsById = new Dictionary<int, OvertimeDecisionDto>();
        foreach (var decision in decisions)
        {
            if (decision == null || decision.RequestId <= 0)
            {
                throw new BusinessException("Invalid overtime request ID.");
            }

            if (!decisionsById.TryAdd(decision.RequestId, decision))
            {
                throw new BusinessException("Each overtime request can only have one decision.");
            }

            if (decision.Action is not ("Paid" or "TimeOff" or "Return"))
            {
                throw new BusinessException("Select Paid, Time Off or Return to Employee for each request.");
            }

            if (decision.Action == "Return")
            {
                if (string.IsNullOrWhiteSpace(decision.ReturnReason))
                {
                    throw new BusinessException("Please provide a return reason.");
                }

                if (decision.ReturnReason.Trim().Length > 500)
                {
                    throw new BusinessException("The return reason cannot exceed 500 characters.");
                }
            }
            else if (!string.IsNullOrWhiteSpace(decision.ReturnReason))
            {
                throw new BusinessException("Approved requests cannot include a return reason.");
            }
        }

        // Check the whole batch and save it in one transaction.
        await using var transaction = await _db.Database.BeginTransactionAsync(
            System.Data.IsolationLevel.Serializable);
        await OvertimePeriodService.LockAsync(_db);

        var employeeIds = await _employeeDirectory.GetTeamEmployeeIds(managerId);
        var requestIds = decisionsById.Keys.ToArray();
        var requests = await _db.OvertimeRequests
            .Where(request => requestIds.Contains(request.Id) && employeeIds.Contains(request.EmployeeId))
            .ToListAsync();

        if (requests.Count != requestIds.Length)
        {
            throw new UnauthorizedAccessException("One or more selected requests are unavailable to you.");
        }

        foreach (var request in requests)
        {
            // The original approve endpoint accepts both stages. Each tab reviews only its own stage.
            if (requiredStatus != null && request.Status != requiredStatus)
                throw new BusinessException("A selected request has changed. Refresh and try again.");

            bool returnedProject = request.OvertimeType == "Project" &&
                request.Status == "ReturnedByProjectManager";
            if (request.Status != "Submitted" && !returnedProject)
                throw new BusinessException("A selected request is unavailable for this decision.");

            var action = decisionsById[request.Id].Action;
            bool compensationLocked = returnedProject || request.CompensationType != null;
            if (compensationLocked && action != "Return" && action != request.CompensationType)
                throw new BusinessException("Reapproval must keep the existing compensation type.");
        }

        var approvals = requests.Where(request => decisionsById[request.Id].Action != "Return").ToList();
        await _periodService.ValidateApprovalsAsync(approvals,
            approvals.Where(request => decisionsById[request.Id].Action == "Paid").Select(request => request.Id).ToArray());

        var reviewedAt = DateTime.UtcNow;
        foreach (var request in requests)
        {
            var decision = decisionsById[request.Id];
            bool returned = decision.Action == "Return";
            var status = request.OvertimeType == "Project" ? "ApprovedByManager" : "Approved";
            var action = request.Status == "ReturnedByProjectManager"
                ? OvertimeHistoryAction.Reapproved : OvertimeHistoryAction.Approved;
            if (returned)
            {
                status = "ReturnedByManager";
                action = OvertimeHistoryAction.Returned;
            }
            var compensationType = returned ? request.CompensationType : decision.Action;
            var reason = returned ? decision.ReturnReason?.Trim() : null;
            _db.OvertimeHistoryEvents.Add(new OvertimeHistoryEvent(
                request, action,
                managerId, "Manager", status, compensationType, reason, reviewedAt));

            request.Status = status;
            request.CompensationType = compensationType;
            request.RejectionReason = reason;
            request.ReviewedBy = managerId;
            request.ReviewedAt = reviewedAt;
        }

        await _db.SaveChangesAsync();
        await transaction.CommitAsync();
        return requests.Count;
    }
}
