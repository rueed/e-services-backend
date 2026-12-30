using System.Globalization;
using Microsoft.EntityFrameworkCore;
using PerformanceApi.Data;
using PerformanceApi.Dtos;
using PerformanceApi.Models;

namespace PerformanceApi.Services;

// The deadlines on top of the Evaluation flow. HR sets two windows inside a PerformanceYear
// (Settings > Assessment Setup): the employee's self-assessment window and the manager window.
// - Self-rating (PUT evaluations/objectives/{id}/self) only inside the self window. Before it
//   opens or after it closes the employee can't rate.
// - After the self window closes, an objective the employee did not rate can be rated by the
//   manager alone (PUT .../review with a rating); it is flagged Objective.SelfRatingMissed.
// - The manager can review at any time, also before their window opens and after it closes
//   (late). The manager window sets the deadline for the reminders and the HR overdue notice.
// - Once the self window opens, objectives of that year can no longer be revised.
// A year without windows works as before: no limits, no deadline emails.
public static class EvaluationWindows
{
    public const string SelfMissedMessage = "Employee did not submit a self-assessment before the deadline.";

    public static bool HasWindows(PerformanceYear? year) =>
        year?.SelfAssessmentStart != null && year.SelfAssessmentEnd != null &&
        year.ManagerAssessmentStart != null && year.ManagerAssessmentEnd != null;

    // the self window has opened (from then on, no more "Revise")
    public static bool Started(PerformanceYear? year, DateTime today) =>
        HasWindows(year) && today >= year!.SelfAssessmentStart!.Value;

    public static bool SelfNotOpenYet(PerformanceYear? year, DateTime today) =>
        HasWindows(year) && today < year!.SelfAssessmentStart!.Value;

    public static bool SelfOpen(PerformanceYear? year, DateTime today) =>
        HasWindows(year) && today >= year!.SelfAssessmentStart!.Value && today <= year.SelfAssessmentEnd!.Value;

    // the self deadline has passed: unrated objectives are now the manager's alone
    public static bool SelfClosed(PerformanceYear? year, DateTime today) =>
        HasWindows(year) && today > year!.SelfAssessmentEnd!.Value;

    public static bool ManagerOpen(PerformanceYear? year, DateTime today) =>
        HasWindows(year) && today >= year!.ManagerAssessmentStart!.Value && today <= year.ManagerAssessmentEnd!.Value;

    public static bool ManagerClosed(PerformanceYear? year, DateTime today) =>
        HasWindows(year) && today > year!.ManagerAssessmentEnd!.Value;

    public static string Day(DateTime date) => date.ToString("d MMM yyyy", CultureInfo.InvariantCulture);

    // the year's windows for the pages, or null
    public static object? Describe(PerformanceYear? year, DateTime today) => !HasWindows(year) ? null : new
    {
        selfStart = year!.SelfAssessmentStart, selfEnd = year.SelfAssessmentEnd,
        managerStart = year.ManagerAssessmentStart, managerEnd = year.ManagerAssessmentEnd,
        selfNotOpenYet = SelfNotOpenYet(year, today),
        selfOpen = SelfOpen(year, today),
        selfClosed = SelfClosed(year, today),
        managerOpen = ManagerOpen(year, today),
        managerClosed = ManagerClosed(year, today),
        selfMissedMessage = SelfMissedMessage,
    };

    // Settings > Assessment Setup: returns an error message, or null when the windows are fine.
    // Also run when the year's own dates change, so the windows always stay inside the year.
    public static string? ValidateWindows(DateTime yearStart, DateTime yearEnd,
        DateTime? selfStart, DateTime? selfEnd, DateTime? managerStart, DateTime? managerEnd)
    {
        var given = new[] { selfStart, selfEnd, managerStart, managerEnd }.Count(d => d != null);
        if (given == 0) return null;
        if (given != 4) return "Please choose all four dates: the start and end of both windows";

        var (s1, e1, s2, e2) = (selfStart!.Value.Date, selfEnd!.Value.Date, managerStart!.Value.Date, managerEnd!.Value.Date);
        if (e1 < s1) return "The self-assessment window must end on or after its start date";
        if (e2 < s2) return "The manager window must end on or after its start date";
        var inside = $"inside the year ({Day(yearStart)} – {Day(yearEnd)})";
        if (s1 < yearStart.Date || e1 > yearEnd.Date) return $"The self-assessment window must be {inside}";
        if (s2 < yearStart.Date || e2 > yearEnd.Date) return $"The manager window must be {inside}";
        if (s2 < s1) return "The manager window can't start before the self-assessment window";
        if (e2 < e1) return "The manager window must end on or after the self-assessment window ends";
        return null;
    }

    public static string? ValidateWindows(PerformanceYear year, AssessmentWindowsDto dto) =>
        ValidateWindows(year.StartDate, year.EndDate,
            dto.SelfAssessmentStart, dto.SelfAssessmentEnd, dto.ManagerAssessmentStart, dto.ManagerAssessmentEnd);

    // One employee being evaluated in a year: their latest objective version, all approved.
    public sealed record Rated(int Id, string Title, int? Weight, int? SelfRating, int? ManagerRating);

    public sealed record Evaluated(string EmployeeCode, string FullName, string? ManagerCode, List<Rated> Objectives)
    {
        public bool SelfDone => Objectives.All(o => o.SelfRating != null);
        public bool ManagerDone => Objectives.All(o => o.ManagerRating != null);

        // an objective waits for the manager once it is self-rated or the self deadline passed
        public bool WaitingOnManager(bool selfClosed) =>
            Objectives.Any(o => o.ManagerRating == null && (o.SelfRating != null || selfClosed));
    }

    // Everyone evaluated in this year: active employees whose latest objective version in the
    // year is approved (only approved objectives can be rated). Used by the deadline emails and
    // the HR dashboard, so both count the same people.
    public static async Task<List<Evaluated>> EvaluatedAsync(AppDbContext db, PerformanceYear year, CancellationToken ct = default)
    {
        var objectives = await db.Objectives.AsNoTracking()
            .Where(o => o.PerformanceYearId == year.Id)
            .Select(o => new { o.Id, o.EmployeeCode, o.Version, o.Status, o.Title, o.Weight, o.SelfRating, o.ManagerRating })
            .ToListAsync(ct);
        var latestSets = objectives.GroupBy(o => o.EmployeeCode)
            .Select(g => g.Where(o => o.Version == g.Max(x => x.Version)).OrderBy(o => o.Id).ToList())
            .Where(set => set.All(o => o.Status == ObjectiveStatus.Approved))
            .ToDictionary(set => set[0].EmployeeCode);
        if (latestSets.Count == 0) return [];

        var codes = latestSets.Keys.ToList();
        var people = await db.Users.AsNoTracking()
            .Where(u => codes.Contains(u.EmployeeCode) && u.IsActive && !u.IsDeleted)
            .Select(u => new { u.EmployeeCode, u.FullName, u.ManagerCode })
            .ToListAsync(ct);
        return people.Select(p => new Evaluated(p.EmployeeCode, p.FullName, p.ManagerCode,
            latestSets[p.EmployeeCode].Select(o => new Rated(o.Id, o.Title, o.Weight, o.SelfRating, o.ManagerRating)).ToList())).ToList();
    }
}
