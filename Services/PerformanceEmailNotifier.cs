using System.Text;
using Microsoft.EntityFrameworkCore;
using PerformanceApi.Data;
using PerformanceApi.Models;

namespace PerformanceApi.Services;

// Every hand-off between an employee and their manager on Objectives / Evaluations.
public enum PerformanceEmailKind
{
    // employee -> manager
    ObjectivesSubmitted,
    ObjectivesResubmitted,
    SelfRated,
    SignedOff,
    ReviewRequested,

    // manager -> employee
    ObjectivesApproved,
    ObjectivesRejected,
    RatingsAccepted,
    RatingsReEvaluated,
    ManagerReplied,
    RatedWithoutSelf,           // the employee missed the self deadline; the manager rated alone

    // Evaluation deadlines (EvaluationDeadlineWorker), sent with NotifyRecipient
    EvaluationSelfReminder,     // to the employee: the self-assessment window closes soon
    EvaluationManagerReminder,  // to the manager: the manager window closes soon (one email for the team)
    EvaluationOverdueHr,        // to HR: the manager window closed with ratings still missing
}

// One objective in an email, with an optional detail such as "4/5". Submission emails also
// carry the description and the period ("1 Jan 2027 – 30 Jun 2027").
public sealed record PerformanceEmailItem(string Title, string? Detail = null, string? Description = null, string? Period = null);

// Sends the Performance emails in the background.
//
// "Treat the batch as one": objectives always move together, but the frontend sends the
// rating actions (self-rate, accept, re-evaluate, sign off, ask for review) as one request
// per objective, in parallel. So events with the same action, employee and actor that
// arrive within a short window are merged into ONE email listing every objective.
// Batch actions that are already one request (submit, approve, reject...) give one event.
//
// Resilience: controllers call Notify only after their change is saved; Notify never
// throws, and delivery happens later on this background worker. A bad SMTP config or a
// network problem is logged and never fails or rolls back the action itself.
public sealed class PerformanceEmailNotifier(
    IServiceScopeFactory scopeFactory,
    EmailService emailService,
    IConfiguration configuration,
    ILogger<PerformanceEmailNotifier> logger) : BackgroundService
{
    // Version: which version of the objectives (Settings > Year Setup, "Revise"); different
    // versions are never merged into one email.
    // Recipient: set by NotifyRecipient (the email goes to exactly that person); null for the
    // hand-off emails, whose recipient is the employee or their manager.
    private sealed record Key(PerformanceEmailKind Kind, string EmployeeCode, string ActorCode, int Version, string? Recipient = null);

    private sealed class Pending
    {
        public required DateTime FirstAt { get; init; }
        public List<PerformanceEmailItem> Items { get; } = [];
        public string? Note { get; set; }
    }

    private readonly object _gate = new();
    private readonly Dictionary<Key, Pending> _pending = [];

    private bool Enabled => configuration.GetValue("PerformanceEmails:Enabled", true);

    private TimeSpan Window =>
        TimeSpan.FromSeconds(Math.Clamp(configuration.GetValue("PerformanceEmails:BatchWindowSeconds", 5), 1, 60));

    // employeeCode: whose objectives / evaluation this is. actorCode: who did the action.
    // version: the objectives' version; from 2 on, the subject says "version 2 of ...".
    public void Notify(PerformanceEmailKind kind, string employeeCode, string actorCode,
        IEnumerable<PerformanceEmailItem> items, string? note = null, int version = 1)
    {
        try
        {
            if (!Enabled) return;
            lock (_gate)
            {
                var key = new Key(kind, employeeCode, actorCode, Math.Max(version, 1));
                if (!_pending.TryGetValue(key, out var pending))
                    _pending[key] = pending = new Pending { FirstAt = DateTime.UtcNow };
                pending.Items.AddRange(items);
                if (!string.IsNullOrWhiteSpace(note)) pending.Note = note.Trim();
            }
        }
        catch (Exception exception)
        {
            logger.LogError("Performance email for {Kind} could not be queued: {ErrorType}.", kind, exception.GetType().Name);
        }
    }

    // An email to one given person (assessment reminders, HR notices). note: for the reminder
    // kinds, the deadline text, e.g. "in 3 days (2 Jan 2027)". Same queue and template as above.
    public void NotifyRecipient(PerformanceEmailKind kind, string recipientCode,
        IEnumerable<PerformanceEmailItem> items, string? note = null)
    {
        try
        {
            if (!Enabled) return;
            lock (_gate)
            {
                var key = new Key(kind, recipientCode, recipientCode, 1, recipientCode);
                if (!_pending.TryGetValue(key, out var pending))
                    _pending[key] = pending = new Pending { FirstAt = DateTime.UtcNow };
                pending.Items.AddRange(items);
                if (!string.IsNullOrWhiteSpace(note)) pending.Note = note.Trim();
            }
        }
        catch (Exception exception)
        {
            logger.LogError("Performance email for {Kind} could not be queued: {ErrorType}.", kind, exception.GetType().Name);
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
                await FlushAsync(DateTime.UtcNow - Window, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }

        // shutting down: try to send what is still waiting, with a short deadline
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await FlushAsync(DateTime.MaxValue, deadline.Token);
    }

    private async Task FlushAsync(DateTime startedBefore, CancellationToken cancellationToken)
    {
        List<(Key Key, Pending Pending)> due;
        lock (_gate)
        {
            due = _pending.Where(entry => entry.Value.FirstAt <= startedBefore)
                .Select(entry => (entry.Key, entry.Value)).ToList();
            foreach (var (key, _) in due) _pending.Remove(key);
        }

        foreach (var (key, pending) in due)
        {
            try
            {
                await SendAsync(key, pending, cancellationToken);
            }
            catch (Exception exception)
            {
                logger.LogError("Performance email {Kind} for employee {EmployeeCode} failed: {ErrorType}.",
                    key.Kind, key.EmployeeCode, exception.GetType().Name);
            }
        }
    }

    private static bool GoesToManager(PerformanceEmailKind kind) => kind is
        PerformanceEmailKind.ObjectivesSubmitted or PerformanceEmailKind.ObjectivesResubmitted or
        PerformanceEmailKind.SelfRated or PerformanceEmailKind.SignedOff or PerformanceEmailKind.ReviewRequested;

    private async Task SendAsync(Key key, Pending pending, CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        if (key.Recipient != null)
        {
            var person = await db.Users.AsNoTracking()
                .Where(u => u.EmployeeCode == key.Recipient)
                .Select(u => new { u.FullName, u.Email, u.IsActive, u.IsDeleted })
                .FirstOrDefaultAsync(cancellationToken);
            if (person == null || !person.IsActive || person.IsDeleted || string.IsNullOrWhiteSpace(person.Email))
            {
                logger.LogInformation("Performance email {Kind} skipped: no active recipient.", key.Kind);
                return;
            }
            var (s, b, h) = Compose(key.Kind, person.FullName, "", pending.Items, pending.Note);
            await emailService.SendAsync(person.Email, s, b, "Performance " + key.Kind, cancellationToken, h);
            return;
        }

        var employee = await db.Users.AsNoTracking()
            .Where(u => u.EmployeeCode == key.EmployeeCode)
            .Select(u => new { u.FullName, u.Email, u.ManagerCode, u.IsActive, u.IsDeleted })
            .FirstOrDefaultAsync(cancellationToken);
        if (employee == null) return;

        // employee -> their current manager; manager -> the employee
        var otherCode = GoesToManager(key.Kind) ? employee.ManagerCode : key.ActorCode;
        var other = otherCode == null ? null : await db.Users.AsNoTracking()
            .Where(u => u.EmployeeCode == otherCode)
            .Select(u => new { u.FullName, u.Email, u.IsActive, u.IsDeleted })
            .FirstOrDefaultAsync(cancellationToken);

        var (recipientEmail, recipientActive, recipientName, actorName) = GoesToManager(key.Kind)
            ? (other?.Email, other is { IsActive: true, IsDeleted: false }, other?.FullName, employee.FullName)
            : (employee.Email, employee is { IsActive: true, IsDeleted: false }, employee.FullName, other?.FullName ?? "Your manager");

        var (subject, body, html) = Compose(key.Kind, recipientName ?? "", actorName, pending.Items, pending.Note, key.Version);

        if (string.IsNullOrWhiteSpace(recipientEmail) || !recipientActive)
        {
            logger.LogInformation("Performance email {Kind} for employee {EmployeeCode} skipped: no active recipient.",
                key.Kind, key.EmployeeCode);
            return;
        }

        // EmailService logs failures itself (without addresses) and never throws
        await emailService.SendAsync(recipientEmail, subject, body, "Performance " + key.Kind, cancellationToken, html);
    }

    private (string Subject, string Body, string Html) Compose(PerformanceEmailKind kind, string recipientName, string actor,
        List<PerformanceEmailItem> items, string? note, int version = 1)
    {
        var count = items.Count;
        // version 1 reads as before; from version 2 the line names the version too
        var objectives = (count == 1 ? "1 objective" : $"{count} objectives") + (version > 1 ? $" (version {version})" : "");
        var (subject, line, noteLabel, page) = kind switch
        {
            PerformanceEmailKind.ObjectivesSubmitted => ($"{actor} submitted {objectives} for your approval",
                $"{actor} submitted {objectives} for your approval:", null, "/performance/my-team"),
            PerformanceEmailKind.ObjectivesResubmitted => ($"{actor} resubmitted {objectives} for your approval",
                $"{actor} updated and resubmitted {objectives} that you had rejected:", null, "/performance/my-team"),
            PerformanceEmailKind.SelfRated => ($"{actor} rated their objectives",
                $"{actor} sent you their self-ratings for {objectives}:", null, "/performance/team-evaluations"),
            PerformanceEmailKind.SignedOff => ($"{actor} signed off on their evaluation",
                $"{actor} signed off on the final ratings for {objectives}. Their evaluation is complete:", null, "/performance/team-evaluations"),
            PerformanceEmailKind.ReviewRequested => ($"{actor} asked you to review their ratings again",
                $"{actor} asked you to look again at your ratings for {objectives}:", "Their message", "/performance/team-evaluations"),
            PerformanceEmailKind.ObjectivesApproved => ("Your objectives were approved",
                $"{actor} approved your {objectives}:", null, "/performance/objectives"),
            PerformanceEmailKind.ObjectivesRejected => ("Your objectives need changes",
                $"{actor} rejected your {objectives}. Please update them and submit again:", "Reason", "/performance/objectives"),
            PerformanceEmailKind.RatingsAccepted => ("Your manager accepted your ratings",
                $"{actor} accepted your self-ratings for {objectives}. The ratings are now final. Please sign off, or ask for another review if you have a question:", null, "/performance/evaluations"),
            PerformanceEmailKind.RatingsReEvaluated => ("Your manager re-evaluated your ratings",
                $"{actor} changed the ratings for {objectives}. The new ratings are final. Please sign off, or ask for another review if you have a question:", "Manager's comment", "/performance/evaluations"),
            PerformanceEmailKind.ManagerReplied => ("Your manager replied to your review request",
                $"{actor} replied to your review request. The ratings for {objectives} are final and stay the same. Please sign off or ask for another review:", "Manager's reply", "/performance/evaluations"),
            PerformanceEmailKind.RatedWithoutSelf => ("Your manager rated your objectives",
                $"You did not rate {objectives} before the self-assessment deadline, so {actor} rated them. The ratings are final. Please sign off, or ask for another review if you have a question:", "Manager's comment", "/performance/evaluations"),
            // note = the deadline text, e.g. "in 3 days (2 Jan 2027)"
            PerformanceEmailKind.EvaluationSelfReminder => ($"Reminder: rate your objectives by {note}",
                $"The self-assessment closes {note}. Please rate these objectives before then. After the deadline you can't rate them any more, and your manager will rate them without your self-rating:", null, "/performance/evaluations"),
            PerformanceEmailKind.EvaluationManagerReminder => ($"Reminder: {(count == 1 ? "1 team member is" : $"{count} team members are")} waiting for your ratings, due {note}",
                $"The manager evaluation window closes {note}. These team members are waiting for your ratings:", null, "/performance/team-evaluations"),
            PerformanceEmailKind.EvaluationOverdueHr => ($"{(count == 1 ? "1 evaluation is" : $"{count} evaluations are")} overdue",
                $"The manager evaluation window closed {note}, and these employees still have objectives their manager did not rate:", null, "/performance/employees"),
            _ => ("E-Services update", "There is an update on your performance record:", null, "/performance"),
        };

        // version 2+: the subject says which version, so the manager / employee sees it in the inbox
        if (version > 1)
            subject = kind switch
            {
                PerformanceEmailKind.ObjectivesSubmitted => $"{actor} submitted version {version} of their objectives for your approval",
                PerformanceEmailKind.ObjectivesResubmitted => $"{actor} resubmitted version {version} of their objectives for your approval",
                PerformanceEmailKind.SelfRated => $"{actor} rated version {version} of their objectives",
                PerformanceEmailKind.SignedOff => $"{actor} signed off on the evaluation of version {version} of their objectives",
                PerformanceEmailKind.ReviewRequested => $"{actor} asked you to review their ratings for version {version} of their objectives again",
                PerformanceEmailKind.ObjectivesApproved => $"Version {version} of your objectives was approved",
                PerformanceEmailKind.ObjectivesRejected => $"Version {version} of your objectives needs changes",
                PerformanceEmailKind.RatingsAccepted => $"Your manager accepted your ratings for version {version} of your objectives",
                PerformanceEmailKind.RatingsReEvaluated => $"Your manager re-evaluated your ratings for version {version} of your objectives",
                PerformanceEmailKind.ManagerReplied => $"Your manager replied to your review request on version {version} of your objectives",
                PerformanceEmailKind.RatedWithoutSelf => $"Your manager rated version {version} of your objectives",
                _ => subject,
            };

        var body = new StringBuilder();
        body.AppendLine($"Hi {recipientName},").AppendLine().AppendLine(line);
        foreach (var item in items)
            body.AppendLine(item.Detail == null ? $"  - {item.Title}" : $"  - {item.Title}: {item.Detail}");
        if (noteLabel != null && !string.IsNullOrWhiteSpace(note))
            body.AppendLine().AppendLine($"{noteLabel}: {note}");

        var appUrl = configuration["PerformanceEmails:AppUrl"]?.TrimEnd('/');
        var link = string.IsNullOrWhiteSpace(appUrl) ? null : appUrl + page;
        body.AppendLine().AppendLine(link == null
            ? "Open E-Services (Performance) to see the details."
            : $"Open E-Services to see the details: {link}");
        body.AppendLine().AppendLine("E-Services Team");

        var html = PerformanceEmailTemplate.Render(subject, recipientName, line, items,
            noteLabel, note, link, version);
        return (subject, body.ToString(), html);
    }
}
