using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using PerformanceApi.Data;
using PerformanceApi.Dtos;
using PerformanceApi.Models;
using TimeSheetSystem.Exceptions;

namespace PerformanceApi.Services;

public class OvertimePeriodService(AppDbContext db)
{
    internal static DateOnly Today() => DateOnly.FromDateTime(
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("Asia/Amman")));

    // All period edits and overtime transitions take this transaction-owned lock first.
    // This also works when a department has no existing periods or a request spans periods.
    internal static async Task LockAsync(AppDbContext db)
    {
        try
        {
            await db.Database.ExecuteSqlRawAsync("""
                DECLARE @result int;
                EXEC @result = sys.sp_getapplock
                    @Resource = N'OvertimePeriodBalance', @LockMode = 'Exclusive',
                    @LockOwner = 'Transaction', @LockTimeout = 15000;
                IF @result < 0 THROW 51021, 'Overtime period lock unavailable.', 1;
                """);
        }
        catch (SqlException ex) when (ex.Number == 51021)
        {
            throw new BusinessException("Overtime periods are being updated. Please try again.");
        }
    }

    private IQueryable<OvertimePeriodDto> SelectPeriods(IQueryable<OvertimePeriod> periods)
    {
        var today = Today();
        return periods.Select(period => new OvertimePeriodDto(
            period.Id, period.DepartmentId, period.Department.Name, period.StartDate, period.EndDate,
            period.EndDate < today ? "Previous" : period.StartDate > today ? "Upcoming" : "Current",
            period.AllocatedMinutes,
            period.Entries.Where(entry => entry.OvertimeRequest.CompensationType == "Paid" &&
                entry.OvertimeRequest.Status == "Approved").Sum(entry => (long?)entry.Minutes) ?? 0,
            period.Entries.Where(entry => entry.OvertimeRequest.CompensationType == "Paid" &&
                entry.OvertimeRequest.Status == "ApprovedByManager").Sum(entry => (long?)entry.Minutes) ?? 0,
            period.CreatedAt, period.UpdatedAt));
    }

    public Task<List<OvertimePeriodDto>> GetPeriodsAsync(
        int? departmentId = null, string? status = null, DateOnly? startDate = null, DateOnly? endDate = null)
    {
        var today = Today();
        var periods = db.OvertimePeriods.AsNoTracking().AsQueryable();
        if (departmentId.HasValue)
            periods = periods.Where(period => period.DepartmentId == departmentId);
        if (startDate.HasValue)
            periods = periods.Where(period => period.StartDate == startDate);
        if (endDate.HasValue)
            periods = periods.Where(period => period.EndDate == endDate);

        periods = status switch
        {
            null or "" => periods,
            "Current" => periods.Where(period => period.StartDate <= today && period.EndDate >= today),
            "Previous" => periods.Where(period => period.EndDate < today),
            "Upcoming" => periods.Where(period => period.StartDate > today),
            _ => throw new BusinessException("Select Current, Previous or Upcoming.")
        };

        return SelectPeriods(periods.OrderBy(period => period.StartDate)
            .ThenBy(period => period.EndDate).ThenBy(period => period.DepartmentId)).ToListAsync();
    }

    public Task<OvertimePeriodDto?> GetPeriodAsync(int id, int? departmentId = null) =>
        SelectPeriods(db.OvertimePeriods.AsNoTracking().Where(period => period.Id == id &&
            (!departmentId.HasValue || period.DepartmentId == departmentId))).SingleOrDefaultAsync();

    public async Task<int> GetDepartmentIdAsync(int userId)
    {
        var departmentId = await db.Users.Where(user => user.Id == userId && user.IsActive && !user.IsDeleted)
            .Select(user => (int?)user.DepartmentId).SingleOrDefaultAsync();
        return departmentId ?? throw new BusinessException("Employee department not found.");
    }

    public async Task<int?> SavePeriodAsync(int? id, int actorId, SaveOvertimePeriodDto request)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        await LockAsync(db);

        var result = await SaveLockedAsync(id, actorId, request);
        await transaction.CommitAsync();
        return result;
    }

    public async Task<OvertimePeriodDto?> UpdateIntervalAsync(int id, int actorId, UpdatePeriodIntervalDto dates)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        await LockAsync(db);
        var departmentId = await GetDepartmentIdAsync(actorId);
        var period = await GetPeriodAsync(id, departmentId);
        if (period == null) return null;
        if (period.Status != "Current")
            throw new BusinessException("Only current overtime periods can be edited.");

        // Read the allocation under the same lock as HR edits. Managers only supply dates.
        await SaveLockedAsync(id, actorId, new SaveOvertimePeriodDto(
            departmentId, dates.StartDate, dates.EndDate, period.AllocatedMinutes));
        var updated = await GetPeriodAsync(id, departmentId);
        await transaction.CommitAsync();
        return updated;
    }

    private async Task<int?> SaveLockedAsync(int? id, int actorId, SaveOvertimePeriodDto request)
    {
        var today = Today();
        if (request.StartDate == default || request.EndDate == default || request.EndDate < request.StartDate)
            throw new BusinessException("Enter a valid period with an end date on or after its start date.");
        if (request.StartDate > today)
            throw new BusinessException("Overtime periods cannot start in the future.");
        if (request.AllocatedMinutes < 0)
            throw new BusinessException("Allocated minutes cannot be negative.");
        if (!await db.Departments.AnyAsync(department => department.Id == request.DepartmentId))
            throw new BusinessException("Department not found.");

        OvertimePeriod? period = null;
        if (id.HasValue)
        {
            period = await db.OvertimePeriods.SingleOrDefaultAsync(item => item.Id == id);
            if (period == null) return null;
            if (period.EndDate < today)
                throw new BusinessException("Previous overtime periods are read-only.");

            if (await db.OvertimePeriodEntries.AnyAsync(entry => entry.OvertimePeriodId == id &&
                (period.DepartmentId != request.DepartmentId ||
                 entry.WorkedDate < request.StartDate || entry.WorkedDate > request.EndDate)))
                throw new BusinessException("The change would invalidate overtime entries already linked to this period.");

            var balance = await GetPeriodAsync(period.Id);
            if (balance != null && request.AllocatedMinutes < balance.UsedMinutes + balance.ReservedMinutes)
                throw new BusinessException("Allocated minutes cannot be less than used and reserved minutes.");
        }

        if (await db.OvertimePeriods.AnyAsync(existing => existing.Id != id &&
            existing.DepartmentId == request.DepartmentId &&
            existing.StartDate <= request.EndDate && existing.EndDate >= request.StartDate))
            throw new BusinessException("These dates overlap another overtime period for this department.");

        if (period == null)
        {
            period = new OvertimePeriod { CreatedBy = actorId, CreatedAt = DateTime.UtcNow };
            db.OvertimePeriods.Add(period);
        }
        else
        {
            period.UpdatedAt = DateTime.UtcNow;
        }
        period.DepartmentId = request.DepartmentId;
        period.StartDate = request.StartDate;
        period.EndDate = request.EndDate;
        period.AllocatedMinutes = request.AllocatedMinutes;
        await db.SaveChangesAsync();
        return period.Id;
    }

    // The interval is half-open: ending exactly at midnight adds no minutes to the following day.
    internal static List<OvertimePeriodEntry> BuildEntries(
        OvertimeRequest request, DateTime start, DateTime end, IReadOnlyCollection<OvertimePeriod> periods)
    {
        var entries = new List<OvertimePeriodEntry>();
        for (var cursor = start; cursor < end;)
        {
            var date = DateOnly.FromDateTime(cursor);
            var nextDay = cursor.Date.AddDays(1);
            var segmentEnd = end < nextDay ? end : nextDay;

            var period = periods.SingleOrDefault(item => item.StartDate <= date && item.EndDate >= date);
            if (period == null)
                throw new BusinessException(
                    $"No overtime period has been configured for your department for the selected overtime date ({date:yyyy-MM-dd}). Please contact HR.");

            entries.Add(new OvertimePeriodEntry
            {
                OvertimeRequest = request,
                OvertimePeriodId = period.Id,
                WorkedDate = date,
                Minutes = checked((int)(segmentEnd - cursor).TotalMinutes)
            });
            cursor = segmentEnd;
        }
        return entries;
    }

    internal async Task AssignEntriesAsync(OvertimeRequest request, DateTime start, DateTime end, bool resubmitting = false)
    {
        // Keep the original department even if the employee has transferred since submission.
        int? originalDepartment = resubmitting
            ? await db.OvertimePeriodEntries.Where(entry => entry.OvertimeRequestId == request.Id)
                .Select(entry => (int?)entry.OvertimePeriod.DepartmentId).Distinct().SingleOrDefaultAsync()
            : null;
            
        var departmentId = originalDepartment ?? await GetDepartmentIdAsync(request.EmployeeId);
        var first = DateOnly.FromDateTime(start);
        var last = DateOnly.FromDateTime(end);
        var periods = await db.OvertimePeriods.AsNoTracking()
            .Where(period => period.DepartmentId == departmentId &&
                period.StartDate <= last && period.EndDate >= first).ToListAsync();
        var entries = BuildEntries(request, start, end, periods);

        if (resubmitting)
            await db.OvertimePeriodEntries.Where(entry => entry.OvertimeRequestId == request.Id).ExecuteDeleteAsync();
        db.OvertimePeriodEntries.AddRange(entries);
    }

    internal async Task ValidateApprovalsAsync(IReadOnlyCollection<OvertimeRequest> requests, IReadOnlyCollection<int> paidIds)
    {
        if (requests.Count == 0) return;
        var ids = requests.Select(request => request.Id).ToArray();
        var entries = await db.OvertimePeriodEntries.AsNoTracking()
            .Where(entry => ids.Contains(entry.OvertimeRequestId)).ToListAsync();
        foreach (var request in requests)
        {
            if (entries.Where(entry => entry.OvertimeRequestId == request.Id).Sum(entry => (long)entry.Minutes) != request.TotalMinutes)
                throw new BusinessException("This overtime request has no complete period allocation. Ask the employee to resubmit it after periods are configured.");
        }

        // Only pending approvals enter this method; existing reservations are already in the balance.
        var required = entries.Where(entry => paidIds.Contains(entry.OvertimeRequestId))
            .GroupBy(entry => entry.OvertimePeriodId)
            .ToDictionary(group => group.Key, group => group.Sum(entry => (long)entry.Minutes));
        if (required.Count == 0) return;

        var periodIds = required.Keys.ToArray();
        var balances = await SelectPeriods(db.OvertimePeriods.Where(period => periodIds.Contains(period.Id))
            .OrderBy(period => period.Id)).ToListAsync();
        foreach (var balance in balances)
        {
            if (required[balance.Id] > balance.AvailableMinutes)
                throw new BusinessException(
                    $"Insufficient paid overtime balance for {balance.DepartmentName} ({balance.StartDate:yyyy-MM-dd} to {balance.EndDate:yyyy-MM-dd}). Available: {balance.AvailableMinutes} minutes, required: {required[balance.Id]} minutes.");
        }
    }
}
