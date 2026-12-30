using Microsoft.EntityFrameworkCore;
using PerformanceApi.Data;
using PerformanceApi.Models;

namespace PerformanceApi.Services;

// Which objectives count right now.
// - The current year is the PerformanceYear whose dates contain today.
// - Inside a year an employee can revise their objectives as many times as they need. Once
//   the latest version is approved they may "Revise" (also after its evaluation started):
//   the next version starts empty and goes through submit / approve again. Older versions
//   stay in the database and the history. After the year's end date there is no current
//   year, so nothing can be revised any more. Once the year's self-assessment window opens
//   (Settings > Assessment Setup) no new version can be started either, so the evaluation
//   deadlines always apply to the version being rated (EvaluationWindows).
// - An employee's "current set" is their latest version in the current year. Every page
//   (employee, manager, HR) works on current sets only.
public static class ObjectiveCycle
{
    public const int MinObjectives = 3;

    public static DateTime Today => DateTime.Today;

    public static Task<PerformanceYear?> CurrentYearAsync(AppDbContext db)
    {
        var today = Today;
        return db.PerformanceYears.AsNoTracking()
            .FirstOrDefaultAsync(y => y.StartDate <= today && y.EndDate >= today);
    }

    // Objectives that belong to their employee's current set (runs as one SQL query).
    public static IQueryable<Objective> InCurrentSets(this IQueryable<Objective> query, AppDbContext db)
    {
        var today = Today;
        return query.Where(o =>
            o.PerformanceYear!.StartDate <= today && o.PerformanceYear.EndDate >= today &&
            o.Version == db.Objectives
                .Where(x => x.EmployeeCode == o.EmployeeCode && x.PerformanceYearId == o.PerformanceYearId)
                .Max(x => x.Version));
    }

    // Where one employee stands in the current year.
    public static async Task<CycleState> StateAsync(AppDbContext db, string employeeCode)
    {
        var year = await CurrentYearAsync(db);
        if (year == null) return new CycleState(null, 0, false, null, false);

        var mine = db.Objectives.Where(o => o.EmployeeCode == employeeCode && o.PerformanceYearId == year.Id);
        var latest = await mine.Select(o => (int?)o.Version).MaxAsync() ?? 0;
        var set = latest == 0
            ? new List<Objective>()
            : await mine.Where(o => o.Version == latest).AsNoTracking().ToListAsync();

        // An approved set of the current year can be revised, any number of times, even after
        // its evaluation started: the old version keeps its ratings in the database and
        // history, and the new version starts its own evaluation from zero.
        // Not once the assessment started: a version already being written may still be
        // finished, but no new one is started.
        var assessmentStarted = EvaluationWindows.Started(year, Today);
        var canRevise = set.Count > 0 && set.All(o => o.Status == ObjectiveStatus.Approved) && !assessmentStarted;

        // the version a new objective goes into, or null when the employee cannot add one
        int? writeVersion =
            latest == 0 ? 1 :
            set.All(o => o.Status == ObjectiveStatus.Draft) ? latest :
            canRevise ? latest + 1 :
            null;

        return new CycleState(year, latest, canRevise, writeVersion, assessmentStarted);
    }
}

public sealed record CycleState(PerformanceYear? Year, int Version, bool CanRevise, int? WriteVersion, bool AssessmentStarted);
