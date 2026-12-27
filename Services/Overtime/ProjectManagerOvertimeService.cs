using Microsoft.EntityFrameworkCore;
using PerformanceApi.Data;
using PerformanceApi.Dtos;
using PerformanceApi.Models;
using TimeSheetSystem.Exceptions;

namespace PerformanceApi.Services;

public class ProjectManagerOvertimeService
{
    private readonly AppDbContext _db;
    private readonly OvertimePeriodService _periodService;

    public ProjectManagerOvertimeService(AppDbContext db, OvertimePeriodService periodService)
    {
        _db = db;
        _periodService = periodService;
    }

    private IQueryable<OvertimeRequest> OwnedProjectRequests(int projectManagerId, bool forReview = false)
    {
        // Lock selected rows until the review and its history entries commit together.
        var requests = forReview
            ? _db.OvertimeRequests.FromSqlRaw("SELECT * FROM dbo.OvertimeRequests WITH (UPDLOCK, HOLDLOCK)")
            : _db.OvertimeRequests.AsQueryable();

        return requests.Where(request =>
            request.OvertimeType == "Project" && request.Project != null &&
            request.Project.CreatedBy == projectManagerId);
    }

    public Task<int> GetActionCountAsync(int projectManagerId, OvertimeFilters? filters = null)
    {
        return OvertimeQueries.ForNotifications(_db, OwnedProjectRequests(projectManagerId),
            filters, OvertimeQueries.ListView.Project)
            .CountAsync(request => request.Status == "ApprovedByManager");
    }

    public Task<List<ProjectOvertimeTotalDto>> GetProjectOvertimeTotalsAsync(
        int projectManagerId, OvertimeFilters filters)
    {
        var start = filters.MonthStart();
        var end = start.AddMonths(1);
        var approved = OwnedProjectRequests(projectManagerId).Where(r => r.Status == "Approved");
        var matches = OvertimeQueries.Filter(_db, approved, filters, OvertimeQueries.ListView.History, start);

        // Sum just the intersection with the selected Jordan calendar month, before paging.
        return _db.Projects
            .Where(p => p.CreatedBy == projectManagerId && (!filters.ProjectId.HasValue || p.Id == filters.ProjectId))
            .OrderBy(p => p.Name).ThenBy(p => p.Id)
            .Select(p => new ProjectOvertimeTotalDto(p.Id, p.Name,
                matches.Where(r => r.ProjectId == p.Id).Sum(r => (long?)EF.Functions.DateDiffMinute(
                    r.StartDateTime < start ? start : r.StartDateTime,
                    r.EndDateTime > end ? end : r.EndDateTime)) ?? 0))
            .ToListAsync();
    }

    public Task<OvertimeRequestList> GetProjectManagerRequestsAsync(int projectManagerId, bool approved, OvertimeFilters filters)
    {
        var requests = OwnedProjectRequests(projectManagerId);
        if (approved)
        {
            requests = requests.Where(request => request.Status == "Approved");
        }
        else
        {
            requests = requests.Where(request =>
                request.Status == "Submitted" || request.Status == "ApprovedByManager" ||
                request.Status == "ReturnedByProjectManager" || request.Status == "ReturnedByManager");
        }

        return OvertimeQueries.ListAsync(_db, requests, filters,
            approved ? OvertimeQueries.ListView.History : OvertimeQueries.ListView.Project);
    }

    public Task<OvertimeRequestDto?> GetProjectRequestAsync(int projectManagerId, int requestId)
    {
        var requests = OwnedProjectRequests(projectManagerId).Where(request => request.Id == requestId);
        return OvertimeQueries.SelectRequests(_db, requests, includeEmail: true).SingleOrDefaultAsync();
    }

    public Task<List<OvertimeHistoryEventDto>?> GetProjectRequestHistoryAsync(int projectManagerId, int requestId)
    {
        var requests = OwnedProjectRequests(projectManagerId).Where(request => request.Id == requestId);
        return OvertimeQueries.GetRequestHistoryAsync(_db, requests);
    }

    public async Task<int> ReviewProjectRequestsAsync(
        int projectManagerId, IReadOnlyCollection<ProjectOvertimeDecisionDto?>? decisions)
    {
        if (decisions == null || decisions.Count == 0)
            throw new BusinessException("Please select at least one overtime request.");

        var decisionsById = new Dictionary<int, ProjectOvertimeDecisionDto>();
        foreach (var decision in decisions)
        {
            if (decision == null || decision.RequestId <= 0)
                throw new BusinessException("Invalid overtime request ID.");
            if (!decisionsById.TryAdd(decision.RequestId, decision))
                throw new BusinessException("Each overtime request can only have one decision.");
            if (decision.Action is not ("Approve" or "Return"))
                throw new BusinessException("Select Approve or Return for each request.");

            if (decision.Action == "Return")
            {
                if (string.IsNullOrWhiteSpace(decision.ReturnReason))
                    throw new BusinessException("Please provide a return reason.");
                if (decision.ReturnReason.Trim().Length > 500)
                    throw new BusinessException("The return reason cannot exceed 500 characters.");
            }
            else if (!string.IsNullOrWhiteSpace(decision.ReturnReason))
                throw new BusinessException("Approved requests cannot include a return reason.");
        }

        await using var transaction = await _db.Database.BeginTransactionAsync(
            System.Data.IsolationLevel.Serializable);
        await OvertimePeriodService.LockAsync(_db);
        var ids = decisionsById.Keys.ToArray();
        var requests = await OwnedProjectRequests(projectManagerId, forReview: true)
            .Where(request => ids.Contains(request.Id))
            .OrderBy(request => request.Id)
            .ToListAsync();

        if (requests.Count != ids.Length)
            throw new UnauthorizedAccessException("One or more selected requests are unavailable to you.");

        foreach (var request in requests)
        {
            // A returned request can reach the same status again after reapproval.
            if (request.Status != "ApprovedByManager" ||
                request.ReviewedAt != decisionsById[request.Id].ExpectedReviewedAt)
                throw new BusinessException("A selected request has changed. Refresh the requests and try again.");
        }

        // Final approval moves the existing reservation to Used without consuming it again.
        await _periodService.ValidateApprovalsAsync(
            requests.Where(request => decisionsById[request.Id].Action == "Approve").ToList(), []);

        var reviewedAt = DateTime.UtcNow;
        foreach (var request in requests)
        {
            var decision = decisionsById[request.Id];
            bool returned = decision.Action == "Return";
            var status = returned ? "ReturnedByProjectManager" : "Approved";
            var reason = returned ? decision.ReturnReason!.Trim() : null;
            _db.OvertimeHistoryEvents.Add(new OvertimeHistoryEvent(
                request, returned ? OvertimeHistoryAction.Returned : OvertimeHistoryAction.Approved,
                projectManagerId, "ProjectManager", status, request.CompensationType, reason, reviewedAt));

            request.Status = status;
            request.RejectionReason = reason;
            request.ReviewedBy = projectManagerId;
            request.ReviewedAt = reviewedAt;
        }

        await _db.SaveChangesAsync();
        await transaction.CommitAsync();
        return requests.Count;
    }
}
