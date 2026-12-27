using Microsoft.EntityFrameworkCore;
using PerformanceApi.Data;
using PerformanceApi.Dtos;
using PerformanceApi.Models;

namespace PerformanceApi.Services;

internal static class OvertimeQueries
{
    internal static async Task<List<OvertimeHistoryEventDto>?> GetRequestHistoryAsync(AppDbContext db, IQueryable<OvertimeRequest> requests)
    {
        if (!await requests.AnyAsync()) return null;//checks whether the request query contains any recoreds in the bd 

        return await (
            from request in requests
            join entry in db.OvertimeHistoryEvents on request.Id equals entry.OvertimeRequestId
            join actor in db.Users on entry.ActorId equals actor.Id
            orderby entry.ActionAtUtc, entry.Id
            select new OvertimeHistoryEventDto(
                entry.Id, entry.OvertimeRequestId, entry.Action, entry.ActorId, actor.FullName,
                entry.ActorPosition, entry.PreviousStatus, entry.NewStatus,
                entry.PreviousCompensationType, entry.CompensationType, entry.ReturnReason,
                DateTime.SpecifyKind(entry.ActionAtUtc, DateTimeKind.Utc))
        ).ToListAsync();
    }

    internal enum ListView { Employee, Manager, FollowUp, Project, History }

    internal static IQueryable<OvertimeRequest> ForNotifications(AppDbContext db,
        IQueryable<OvertimeRequest> requests, OvertimeFilters? filters, ListView view)
    {
        filters ??= new OvertimeFilters();
        return Filter(db, requests, filters, view, filters.MonthStart());
    }

    internal static IQueryable<OvertimeRequest> Filter(AppDbContext db, IQueryable<OvertimeRequest> requests,
        OvertimeFilters filters, ListView view, DateTime monthStart)
    {
        var monthEnd = monthStart.AddMonths(1);
        // My Submissions shows only the requests worked in the selected month, whatever their status
        if (view is ListView.Employee or ListView.FollowUp)
            requests = requests.Where(r => r.StartDateTime < monthEnd && r.EndDateTime > monthStart);
        else if (view == ListView.History)
            requests = requests.Where(r => r.Status != "Approved" ||
                (r.StartDateTime < monthEnd && r.EndDateTime > monthStart));
        if (filters.ProjectId.HasValue)
            requests = requests.Where(r => r.ProjectId == filters.ProjectId);
        if (filters.OvertimeType != null)
            requests = requests.Where(r => r.OvertimeType == filters.OvertimeType);
        if (filters.Status != null)
        {
            if (view == ListView.Employee && filters.Status == "Submitted")
                requests = requests.Where(r => r.Status == "Submitted" || r.Status == "ApprovedByManager" ||
                    r.Status == "ReturnedByProjectManager");
            else
                requests = requests.Where(r => r.Status == filters.Status);
        }
        if (view is ListView.FollowUp or ListView.Project or ListView.History &&
            !string.IsNullOrWhiteSpace(filters.Email))
        {
            var email = filters.Email.Trim().ToLowerInvariant();
            requests = requests.Where(r => db.Users.Any(u => u.Id == r.EmployeeId && u.Email.ToLower().Contains(email)));
        }
        return requests;
    }

    internal static async Task<OvertimePage> PageAsync(AppDbContext db, IQueryable<OvertimeRequest> authorized,
        OvertimeFilters filters, ListView view)
    {
        var monthStart = filters.MonthStart();
        var requests = Filter(db, authorized, filters, view, monthStart);
        var count = await requests.CountAsync();
        var lastPage = Math.Max(1, (int)Math.Ceiling((double)count / filters.PageSize));
        var page = Math.Min(filters.PageNumber, lastPage);

        var includeEmail = view is ListView.FollowUp or ListView.Project or ListView.History;
        var items = await SelectRequests(db, requests, includeEmail, view, filters.OldestFirst)
            .Skip((page - 1) * filters.PageSize)
            .Take(filters.PageSize)
            .ToListAsync();

        var projects = await db.Projects
            .Where(p => authorized.Any(r => r.ProjectId == p.Id))
            .OrderBy(p => p.Name).ThenBy(p => p.Id)
            .Select(p => new OvertimeProjectDto(p.Id, p.Name)).ToListAsync();

        return new OvertimePage(items, count, page, filters.PageSize, projects);
    }

    internal static IQueryable<OvertimeRequestDto> SelectRequests(AppDbContext db,
        IQueryable<OvertimeRequest> requests, bool includeEmail,
        ListView view = ListView.Project, bool oldestFirst = false)
    {
        var rows = from request in requests
                   join employee in db.Users on request.EmployeeId equals employee.Id
                   select new { request, employee };

        var ordered = view switch
        {
            ListView.Employee => rows.OrderBy(r => r.request.Status == "ReturnedByManager" ? 0 :
                r.request.Status == "Approved" ? 2 : 1),
            ListView.FollowUp => rows.OrderBy(r => r.request.Status == "ReturnedByProjectManager" ? 0 :
                r.request.Status == "ApprovedByManager" ? 1 : 2),
            ListView.Project => rows.OrderBy(r => r.request.Status == "ApprovedByManager" ? 0 :
                r.request.Status == "ReturnedByManager" ? 1 : r.request.Status == "ReturnedByProjectManager" ? 2 : 3),
            _ => rows.OrderBy(r => r.request.Status)
        };
        ordered = oldestFirst
            ? ordered.ThenBy(r => r.request.SubmittedAt).ThenBy(r => r.request.Id)
            : ordered.ThenByDescending(r => r.request.SubmittedAt).ThenByDescending(r => r.request.Id);

        return ordered.Select(row => new OvertimeRequestDto(
                    row.request.Id,
                    row.request.EmployeeId,
                    row.employee.FullName,
                    row.employee.Department == null
                        ? string.Empty
                        : row.employee.Department.Name,
                    row.request.OvertimeType,
                    row.request.ProjectId,
                    row.request.Project == null
                        ? null
                        : row.request.Project.Name,
                    row.request.StartDateTime,
                    row.request.EndDateTime,
                    row.request.TotalMinutes,
                    row.request.Reason,
                    row.request.Status,
                    row.request.SubmittedAt,
                    row.request.ReviewedBy,
                    row.request.ReviewedAt,
                    row.request.CompensationType,
                    row.request.RejectionReason,
                    includeEmail ? row.employee.Email : null,
                    (row.request.Status == "Approved" || row.request.Status == "Rejected") &&
                    !db.OvertimeHistoryEvents.Any(entry => entry.OvertimeRequestId == row.request.Id)));
    }
}
