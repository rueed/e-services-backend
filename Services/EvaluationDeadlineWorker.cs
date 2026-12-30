using Microsoft.EntityFrameworkCore;
using PerformanceApi.Data;
using PerformanceApi.Models;

namespace PerformanceApi.Services;

// Checks the evaluation deadlines (EvaluationWindows) at startup, then every hour, and queues
// the emails on the PerformanceEmailNotifier queue. Only the latest objective version of each
// employee counts, and only once it is approved (EvaluationWindows.EvaluatedAsync):
// - employee: 3 days and 1 day before the self-assessment window closes, listing the
//   objectives they have not rated yet
// - manager:  3 days and 1 day before the manager window closes, ONE email listing every
//   team member with objectives still waiting for the manager's rating
// - HR (Admin users): the day after the manager window closes, the employees whose manager
//   did not rate everything. A notice only: no auto-fill or reassignment.
// Each reminder is sent once: EvaluationNotices keeps a row per (year, employee, kind). If the
// server was down at the 3-day point, it is sent at the next check, as long as the 1-day
// point has not come; from then on only the 1-day reminder goes out.
public sealed class EvaluationDeadlineWorker(
    IServiceScopeFactory scopeFactory,
    PerformanceEmailNotifier emails,
    IConfiguration configuration,
    ILogger<EvaluationDeadlineWorker> logger) : BackgroundService
{
    private TimeSpan Interval =>
        TimeSpan.FromMinutes(Math.Clamp(configuration.GetValue("Evaluations:CheckIntervalMinutes", 60), 1, 24 * 60));

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            // let the app finish starting first
            await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken);
            using var timer = new PeriodicTimer(Interval);
            do
            {
                try
                {
                    await CheckAsync(stoppingToken);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    logger.LogError("Evaluation deadline check failed: {ErrorType}.", exception.GetType().Name);
                }
            } while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }

    private async Task CheckAsync(CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var roles = scope.ServiceProvider.GetRequiredService<AccountRoles>();
        var today = ObjectiveCycle.Today;

        // years whose self window opened, up to a week after the manager window closed
        var weekAgo = today.AddDays(-7);
        var years = await db.PerformanceYears.AsNoTracking()
            .Where(y => y.SelfAssessmentStart != null && y.SelfAssessmentEnd != null &&
                        y.ManagerAssessmentStart != null && y.ManagerAssessmentEnd != null &&
                        y.SelfAssessmentStart <= today && y.ManagerAssessmentEnd >= weekAgo)
            .ToListAsync(cancellationToken);

        foreach (var year in years)
            await CheckYearAsync(db, roles, year, today, cancellationToken);
    }

    // "today (2 Jan 2027)", "tomorrow (...)", "in 3 days (...)"
    private static string Deadline(DateTime end, DateTime today)
    {
        var days = (end - today).Days;
        var when = days <= 0 ? "today" : days == 1 ? "tomorrow" : $"in {days} days";
        return $"{when} ({EvaluationWindows.Day(end)})";
    }

    // which reminder is due: the 3-day one 3 or 2 days before, the 1-day one 1 or 0 days before
    private static EvaluationNoticeKind? ReminderDue(DateTime end, DateTime today, EvaluationNoticeKind threeDay, EvaluationNoticeKind oneDay)
    {
        var days = (end - today).Days;
        return days is 2 or 3 ? threeDay : days is 0 or 1 ? oneDay : null;
    }

    private async Task CheckYearAsync(AppDbContext db, AccountRoles roles, PerformanceYear year, DateTime today, CancellationToken ct)
    {
        var (selfStart, selfEnd) = (year.SelfAssessmentStart!.Value, year.SelfAssessmentEnd!.Value);
        var (managerStart, managerEnd) = (year.ManagerAssessmentStart!.Value, year.ManagerAssessmentEnd!.Value);
        var selfClosed = today > selfEnd;

        var people = await EvaluationWindows.EvaluatedAsync(db, year, ct);
        if (people.Count == 0) return;
        var sent = (await db.EvaluationNotices.AsNoTracking()
            .Where(n => n.PerformanceYearId == year.Id)
            .Select(n => new { n.EmployeeCode, n.Kind })
            .ToListAsync(ct)).Select(n => (n.EmployeeCode, n.Kind)).ToHashSet();

        var notices = new List<EvaluationNotice>();
        var outbox = new List<Action>();
        void Record(string employeeCode, EvaluationNoticeKind kind) => notices.Add(new EvaluationNotice
        {
            PerformanceYearId = year.Id, EmployeeCode = employeeCode, Kind = kind, SentAt = DateTime.UtcNow,
        });

        // 1) employees with objectives still to self-rate, the self window closes soon
        if (today >= selfStart && today <= selfEnd &&
            ReminderDue(selfEnd, today, EvaluationNoticeKind.Self3, EvaluationNoticeKind.Self1) is { } selfKind)
        {
            foreach (var person in people.Where(p => !p.SelfDone && !sent.Contains((p.EmployeeCode, selfKind))))
            {
                Record(person.EmployeeCode, selfKind);
                var items = person.Objectives.Where(o => o.SelfRating == null)
                    .Select(o => new PerformanceEmailItem(o.Title, o.Weight == null ? null : $"{o.Weight}%")).ToList();
                var code = person.EmployeeCode;
                outbox.Add(() => emails.NotifyRecipient(PerformanceEmailKind.EvaluationSelfReminder, code, items, Deadline(selfEnd, today)));
            }
        }

        // 2) managers whose window closes soon: one email per manager for the whole team.
        //    Lists everyone the manager still has to rate, also those whose self window is
        //    still open (they will be waiting soon).
        if (today >= managerStart && today <= managerEnd &&
            ReminderDue(managerEnd, today, EvaluationNoticeKind.Manager3, EvaluationNoticeKind.Manager1) is { } managerKind)
        {
            var waiting = people.Where(p => p.ManagerCode != null && !p.ManagerDone && !sent.Contains((p.EmployeeCode, managerKind)));
            foreach (var team in waiting.GroupBy(p => p.ManagerCode!))
            {
                var items = new List<PerformanceEmailItem>();
                foreach (var person in team.OrderBy(p => p.FullName))
                {
                    Record(person.EmployeeCode, managerKind);
                    var total = person.Objectives.Count;
                    var selfRated = person.Objectives.Count(o => o.SelfRating != null);
                    var toRate = person.Objectives.Count(o => o.ManagerRating == null);
                    var self = selfRated == total ? "self-rated"
                        : selfClosed ? (selfRated == 0 ? "missed the self-assessment deadline" : $"self-rated {selfRated} of {total}, missed the deadline for the rest")
                        : $"self-assessment due {EvaluationWindows.Day(selfEnd)}";
                    items.Add(new PerformanceEmailItem(person.FullName, $"{toRate} of {total} objectives to rate, {self}"));
                }
                var managerCode = team.Key;
                outbox.Add(() => emails.NotifyRecipient(PerformanceEmailKind.EvaluationManagerReminder, managerCode, items, Deadline(managerEnd, today)));
            }
        }

        // 3) HR: the manager window closed and these employees still have unrated objectives
        if (today > managerEnd)
        {
            var overdue = people.Where(p => !p.ManagerDone && !sent.Contains((p.EmployeeCode, EvaluationNoticeKind.HrOverdue)))
                .OrderBy(p => p.FullName).ToList();
            if (overdue.Count > 0)
            {
                var managerCodes = overdue.Select(p => p.ManagerCode).Where(c => c != null).Distinct().ToList();
                var managerNames = await db.Users.AsNoTracking()
                    .Where(u => managerCodes.Contains(u.EmployeeCode))
                    .ToDictionaryAsync(u => u.EmployeeCode, u => u.FullName, ct);
                var items = overdue.Select(p => new PerformanceEmailItem(p.FullName,
                    (p.ManagerCode != null && managerNames.TryGetValue(p.ManagerCode, out var name) ? $"Manager: {name}" : "No manager") +
                    $" آ· {p.Objectives.Count(o => o.ManagerRating == null)} of {p.Objectives.Count} objectives not rated")).ToList();
                foreach (var person in overdue) Record(person.EmployeeCode, EvaluationNoticeKind.HrOverdue);

                var hrCodes = await roles.Administrators.Select(r => r.EmployeeCode).Distinct().ToListAsync(ct);
                var closed = EvaluationWindows.Day(managerEnd);
                foreach (var hrCode in hrCodes)
                    outbox.Add(() => emails.NotifyRecipient(PerformanceEmailKind.EvaluationOverdueHr, hrCode, items, closed));
            }
        }

        if (notices.Count == 0) return;
        // remember first, then queue: a crash in between skips a reminder instead of repeating it
        db.EvaluationNotices.AddRange(notices);
        await db.SaveChangesAsync(ct);
        foreach (var send in outbox) send();
        logger.LogInformation("Evaluation deadline check for year {Year}: {Count} reminder(s) queued.", year.Name, outbox.Count);
    }
}
