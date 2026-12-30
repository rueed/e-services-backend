using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PerformanceApi.Authorization;
using PerformanceApi.Data;
using PerformanceApi.Dtos;
using PerformanceApi.Models;
using PerformanceApi.Services;

namespace PerformanceApi.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize(Policy = ServiceEnabledRequirement.PerformancePolicy)]
public class EvaluationsController : ControllerBase
{
    private readonly AppDbContext _context;
    private readonly PerformanceEmailNotifier _emails;

    public EvaluationsController(AppDbContext context, PerformanceEmailNotifier emails)
    {
        _context = context;
        _emails = emails;
    }

    // The rating actions arrive as one request per objective (the frontend sends the whole
    // batch in parallel); the notifier merges them into one email per batch.
    //
    // Every action works on the employee's latest objective version in the evaluation year
    // (ObjectiveCycle.EvaluationYearAsync: the year whose self-assessment window opened most
    // recently, also after that year's end; else the calendar year). When HR set the year's
    // windows (EvaluationWindows), self-rating is only possible inside the self window, and
    // after it the manager can rate unrated objectives alone.

    private async Task<int?> EvaluationYearIdAsync() => (await ObjectiveCycle.EvaluationYearAsync(_context))?.Id;

    // GET api/evaluations/mine -> my objectives in the evaluation year (latest version).
    // The Evaluations page uses this; the Objectives page stays on the calendar year.
    [HttpGet("mine")]
    public async Task<IActionResult> GetMine()
    {
        var employeeCode = await GetMyEmployeeCodeAsync();
        if (employeeCode == null) return Unauthorized();
        var list = await _context.Objectives
            .Where(o => o.EmployeeCode == employeeCode)
            .InEvaluationSets(_context, await EvaluationYearIdAsync())
            .Select(ObjectiveDto.Projection)
            .ToListAsync();
        return Ok(list);
    }

    // GET api/evaluations/team (Manager) -> my active team's objectives in the evaluation year
    [HttpGet("team")]
    [Authorize(Policy = "Manager")]
    public async Task<IActionResult> GetTeam()
    {
        var managerCode = await GetMyEmployeeCodeAsync();
        if (managerCode == null) return Unauthorized();
        var list = await _context.Objectives
            .Where(o => o.User!.ManagerCode == managerCode && o.User.IsActive)
            .InEvaluationSets(_context, await EvaluationYearIdAsync())
            .OrderByDescending(o => o.CreatedAt)
            .Select(ObjectiveDto.Projection)
            .ToListAsync();
        return Ok(list);
    }

    // GET api/evaluations/windows -> the evaluation year and its windows (null when not set),
    // for the banners on My Evaluations and Team Evaluations.
    [HttpGet("windows")]
    public async Task<IActionResult> GetWindows()
    {
        var year = await ObjectiveCycle.EvaluationYearAsync(_context);
        return Ok(new
        {
            year = year == null ? null : new { year.Id, year.Name, year.StartDate, year.EndDate },
            windows = EvaluationWindows.Describe(year, ObjectiveCycle.Today),
        });
    }

    // GET api/evaluations/summary (HR) -> company-wide deadline numbers for the evaluation year,
    // one count per employee. Counts the same people as the deadline emails, so managerOverdue
    // is the list HR was notified about.
    [HttpGet("summary")]
    [Authorize(Roles = AccountRoles.Admin)]
    public async Task<IActionResult> GetSummary()
    {
        var year = await ObjectiveCycle.EvaluationYearAsync(_context);
        var today = ObjectiveCycle.Today;
        var windows = EvaluationWindows.Describe(year, today);
        var yearInfo = year == null ? null : new { year.Id, year.Name, year.StartDate, year.EndDate };
        if (windows == null) return Ok(new { year = yearInfo, windows });

        var people = await EvaluationWindows.EvaluatedAsync(_context, year!);
        var selfClosed = EvaluationWindows.SelfClosed(year, today);
        var managerClosed = EvaluationWindows.ManagerClosed(year, today);
        return Ok(new
        {
            year = yearInfo,
            windows,
            total = people.Count,
            selfSubmitted = people.Count(p => p.SelfDone),
            selfMissed = selfClosed ? people.Count(p => !p.SelfDone) : 0,
            selfPending = selfClosed ? 0 : people.Count(p => !p.SelfDone),
            waitingOnManager = people.Count(p => p.WaitingOnManager(selfClosed)),
            managerOverdue = managerClosed ? people.Count(p => !p.ManagerDone) : 0,
            completed = people.Count(p => p.ManagerDone),
        });
    }

    // The signed-in user's EmployeeCode (the token carries their numeric id).
    private Task<string?> GetMyEmployeeCodeAsync()
    {
        var id = int.TryParse(User.FindFirst("userId")?.Value, out var value) ? value : 0;
        return _context.Users
            .Where(u => u.Id == id)
            .Select(u => u.EmployeeCode)
            .FirstOrDefaultAsync();
    }

    private Task<ObjectiveDto> ToDtoAsync(int objectiveId) =>
        _context.Objectives
            .Where(o => o.Id == objectiveId)
            .Select(ObjectiveDto.Projection)
            .FirstAsync();

    [HttpGet("team-members")]
    [Authorize(Policy = "Manager")]
    public async Task<IActionResult> GetTeamMembers()
    {
        var managerCode = await GetMyEmployeeCodeAsync();

        var members = await _context.Users
            .Where(u => u.ManagerCode == managerCode && u.IsActive)
            .Select(u => new { u.Id, u.FullName, u.Email })
            .ToListAsync();

        return Ok(members);
    }

    // GET /api/evaluations/team-rating-gap (Manager)
    // How far the manager's ratings are from their team's self-ratings: the average of
    // |SelfRating - ManagerRating| over every objective of the manager's active team that
    // has both ratings (an accepted rating counts as a gap of 0).
    [HttpGet("team-rating-gap")]
    [Authorize(Policy = "Manager")]
    public async Task<IActionResult> GetTeamRatingGap()
    {
        var managerCode = await GetMyEmployeeCodeAsync();
        if (managerCode == null) return Unauthorized();

        var gaps = await _context.Objectives
            .Where(o => o.User!.ManagerCode == managerCode && o.User.IsActive
                     && o.SelfRating != null && o.ManagerRating != null)
            .InEvaluationSets(_context, await EvaluationYearIdAsync())
            .Select(o => Math.Abs(o.SelfRating!.Value - o.ManagerRating!.Value))
            .ToListAsync();

        return Ok(new TeamRatingGapDto(
            gaps.Count == 0 ? null : Math.Round(gaps.Average(), 2),
            gaps.Count));
    }

    [HttpPut("objectives/{id:int}/self")]
    public async Task<IActionResult> SaveSelfEvaluation(int id, SelfEvaluationDto dto)
    {
        var employeeCode = await GetMyEmployeeCodeAsync();
        if (employeeCode == null) return Unauthorized();

        if (dto.Rating < 1 || dto.Rating > 5)
            return BadRequest(new { title = "Rating must be between 1 and 5" });

        // only the current set can be rated (an older version stays as it was)
        var objective = await _context.Objectives
            .Include(o => o.PerformanceYear)
            .Where(o => o.Id == id && o.EmployeeCode == employeeCode)
            .InEvaluationSets(_context, await EvaluationYearIdAsync())
            .FirstOrDefaultAsync();

        if (objective == null)
            return NotFound(new { title = "Objective not found" });

        // HR's self-assessment window (when set): rating only inside it
        var year = objective.PerformanceYear;
        var today = ObjectiveCycle.Today;
        if (EvaluationWindows.SelfNotOpenYet(year, today))
            return BadRequest(new { title = $"The self-assessment opens on {EvaluationWindows.Day(year!.SelfAssessmentStart!.Value)}. You can rate your objectives from then until {EvaluationWindows.Day(year.SelfAssessmentEnd!.Value)}" });
        if (EvaluationWindows.SelfClosed(year, today) && objective.SelfRating == null)
            return BadRequest(new { title = $"The self-assessment deadline ({EvaluationWindows.Day(year!.SelfAssessmentEnd!.Value)}) has passed, so you can't rate this objective any more. Your manager will rate it" });

        if (objective.Status != ObjectiveStatus.Approved)
            return BadRequest(new { title = "Only approved objectives can be evaluated" });

        if (objective.EvaluationStatus != EvaluationStatus.NotRated)
            return BadRequest(new { title = "You already rated this objective" });

        objective.SelfRating = dto.Rating;
        objective.EvaluationStatus = EvaluationStatus.PendingManagerReview;
        objective.UpdatedAt = DateTime.UtcNow; // newest activity first in My Team / Team Evaluations

        await _context.SaveChangesAsync();
        _context.HistoryEntries.Add(new HistoryEntry
        {
            EmployeeCode = employeeCode,
            ObjectiveId = objective.Id,
            ObjectiveTitle = objective.Title,
            Action = HistoryAction.SelfRated,
            ActorEmployeeCode = employeeCode,
            Note = $"Rated {dto.Rating}/5",
            CreatedAt = DateTime.UtcNow,
        });
        await _context.SaveChangesAsync();
        _emails.Notify(PerformanceEmailKind.SelfRated, employeeCode, employeeCode,
            [new PerformanceEmailItem(objective.Title, $"{dto.Rating}/5")], version: objective.Version);

        return Ok(await ToDtoAsync(objective.Id));
    }

    [HttpGet("objectives/pending-evaluation")]
    public async Task<IActionResult> GetPendingEvaluation()
    {
        var employeeCode = await GetMyEmployeeCodeAsync();
        if (employeeCode == null) return Unauthorized();

        // outside HR's self-assessment window there is nothing the employee can rate
        var year = await ObjectiveCycle.EvaluationYearAsync(_context);
        if (EvaluationWindows.HasWindows(year) && !EvaluationWindows.SelfOpen(year, ObjectiveCycle.Today))
            return Ok(new { count = 0, items = Array.Empty<object>() });

        var list = await _context.Objectives
            .Where(o => o.EmployeeCode == employeeCode
                     && o.Status == ObjectiveStatus.Approved
                     && o.SelfRating == null)
            .InEvaluationSets(_context, await EvaluationYearIdAsync())
            .Select(o => new { o.Id, o.Title })
            .ToListAsync();

        return Ok(new { count = list.Count, items = list });
    }

    [HttpPut("objectives/{id:int}/review")]
    [Authorize(Policy = "Manager")]
    public async Task<IActionResult> ReviewObjectiveRating(int id, ManagerRatingReviewDto dto)
    {
        var managerCode = await GetMyEmployeeCodeAsync();
        if (managerCode == null) return Unauthorized();

        // only the latest version in the current year (an older version stays as it was)
        var objective = await _context.Objectives
            .Include(o => o.PerformanceYear)
            .Where(o => o.Id == id)
            .InEvaluationSets(_context, await EvaluationYearIdAsync())
            .FirstOrDefaultAsync();
        if (objective == null)
            return NotFound(new { title = "Objective not found" });

        var isMyTeamMember = await _context.Users
            .AnyAsync(u => u.EmployeeCode == objective.EmployeeCode && u.ManagerCode == managerCode && u.IsActive);

        if (!isMyTeamMember)
            return NotFound(new { title = "Objective not found" });

        // the employee missed the self-assessment deadline: the manager rates alone
        if (objective.SelfRating == null && objective.EvaluationStatus == EvaluationStatus.NotRated &&
            objective.Status == ObjectiveStatus.Approved &&
            EvaluationWindows.SelfClosed(objective.PerformanceYear, ObjectiveCycle.Today))
            return await RateAloneAsync(objective, managerCode, dto);

        if (objective.SelfRating == null)
            return BadRequest(new { title = "The employee has not rated this objective yet" });

        if (objective.EvaluationStatus != EvaluationStatus.PendingManagerReview)
            return BadRequest(new { title = "This objective is not waiting for your review right now" });

        // The manager decides once (approve as-is or re-evaluate). After that ManagerRating is
        // final; a later review request is answered with PUT .../reply, which keeps the rating.
        if (objective.ManagerRating != null)
            return BadRequest(new { title = "The rating is already final. Reply to the employee instead." });

        var comment = string.IsNullOrWhiteSpace(dto.Comment) ? null : dto.Comment.Trim();
        HistoryAction action;
        PerformanceEmailKind emailKind;

        if (dto.Rating.HasValue)
        {
            if (dto.Rating < 1 || dto.Rating > 5)
                return BadRequest(new { title = "Rating must be between 1 and 5" });

            if (comment == null)
                return BadRequest(new { title = "Please write a comment explaining the re-evaluation" });

            objective.ManagerRating = dto.Rating.Value;
            objective.ManagerAccepted = false;
            objective.ManagerComment = comment;
            action = HistoryAction.ManagerReEvaluated;
            emailKind = PerformanceEmailKind.RatingsReEvaluated;
        }
        else
        {
            objective.ManagerRating = objective.SelfRating;
            objective.ManagerAccepted = true;
            objective.ManagerComment = null;
            action = HistoryAction.ManagerApproved;
            emailKind = PerformanceEmailKind.RatingsAccepted;
        }

        // either way the employee closes the loop: sign off, or ask for review
        objective.ManagerReply = null;
        objective.EvaluationStatus = EvaluationStatus.AwaitingEmployeeResponse;
        objective.UpdatedAt = DateTime.UtcNow; // newest activity first in My Team / Team Evaluations
        _context.HistoryEntries.Add(new HistoryEntry
        {
            EmployeeCode = objective.EmployeeCode,
            ObjectiveId = objective.Id,
            ObjectiveTitle = objective.Title,
            Action = action,
            ActorEmployeeCode = managerCode,
            Note = objective.ManagerComment,
            CreatedAt = DateTime.UtcNow,
        });
        await _context.SaveChangesAsync();

        var detail = emailKind == PerformanceEmailKind.RatingsReEvaluated
            ? $"your rating {objective.SelfRating}/5, manager's rating {objective.ManagerRating}/5"
            : $"{objective.ManagerRating}/5";
        _emails.Notify(emailKind, objective.EmployeeCode, managerCode,
            [new PerformanceEmailItem(objective.Title, detail)], objective.ManagerComment, version: objective.Version);

        return Ok(await ToDtoAsync(objective.Id));
    }
    // PUT .../review on an objective the employee did not rate before the self deadline: the
    // manager gives the rating (comment optional). Then the usual loop: the employee signs off
    // or asks for review.
    private async Task<IActionResult> RateAloneAsync(Objective objective, string managerCode, ManagerRatingReviewDto dto)
    {
        if (dto.Rating is not (>= 1 and <= 5))
            return BadRequest(new { title = "Please choose a rating between 1 and 5" });

        var comment = string.IsNullOrWhiteSpace(dto.Comment) ? null : dto.Comment.Trim();
        objective.ManagerRating = dto.Rating.Value;
        objective.ManagerAccepted = false;
        objective.ManagerComment = comment;
        objective.ManagerReply = null;
        objective.SelfRatingMissed = true;
        objective.EvaluationStatus = EvaluationStatus.AwaitingEmployeeResponse;
        objective.UpdatedAt = DateTime.UtcNow; // newest activity first in My Team / Team Evaluations
        _context.HistoryEntries.Add(new HistoryEntry
        {
            EmployeeCode = objective.EmployeeCode,
            ObjectiveId = objective.Id,
            ObjectiveTitle = objective.Title,
            Action = HistoryAction.ManagerRatedAlone,
            ActorEmployeeCode = managerCode,
            Note = comment == null ? $"Rated {dto.Rating}/5. {EvaluationWindows.SelfMissedMessage}" : $"Rated {dto.Rating}/5: {comment}",
            CreatedAt = DateTime.UtcNow,
        });
        await _context.SaveChangesAsync();
        _emails.Notify(PerformanceEmailKind.RatedWithoutSelf, objective.EmployeeCode, managerCode,
            [new PerformanceEmailItem(objective.Title, $"{objective.ManagerRating}/5")], comment, version: objective.Version);

        return Ok(await ToDtoAsync(objective.Id));
    }

    // The manager answers a review request once the rating is final: a message only.
    // ManagerRating and ManagerAccepted stay as they are; the employee can sign off again.
    [HttpPut("objectives/{id:int}/reply")]
    [Authorize(Policy = "Manager")]
    public async Task<IActionResult> ReplyToReview(int id, ManagerReplyDto dto)
    {
        var managerCode = await GetMyEmployeeCodeAsync();
        if (managerCode == null) return Unauthorized();

        if (string.IsNullOrWhiteSpace(dto.Message))
            return BadRequest(new { title = "Please write a reply to the employee" });

        var objective = await _context.Objectives
            .Where(o => o.Id == id)
            .InEvaluationSets(_context, await EvaluationYearIdAsync())
            .FirstOrDefaultAsync();
        if (objective == null)
            return NotFound(new { title = "Objective not found" });

        var isMyTeamMember = await _context.Users
            .AnyAsync(u => u.EmployeeCode == objective.EmployeeCode && u.ManagerCode == managerCode && u.IsActive);
        if (!isMyTeamMember)
            return NotFound(new { title = "Objective not found" });

        if (objective.EvaluationStatus != EvaluationStatus.PendingManagerReview)
            return BadRequest(new { title = "This objective is not waiting for your review right now" });

        if (objective.ManagerRating == null)
            return BadRequest(new { title = "Approve or re-evaluate the rating first" });

        var message = dto.Message.Trim();
        objective.ManagerReply = message;
        objective.EvaluationStatus = EvaluationStatus.AwaitingEmployeeResponse;
        objective.UpdatedAt = DateTime.UtcNow; // newest activity first in My Team / Team Evaluations
        _context.HistoryEntries.Add(new HistoryEntry
        {
            EmployeeCode = objective.EmployeeCode,
            ObjectiveId = objective.Id,
            ObjectiveTitle = objective.Title,
            Action = HistoryAction.ManagerReplied,
            ActorEmployeeCode = managerCode,
            Note = message,
            CreatedAt = DateTime.UtcNow,
        });
        await _context.SaveChangesAsync();
        _emails.Notify(PerformanceEmailKind.ManagerReplied, objective.EmployeeCode, managerCode,
            [new PerformanceEmailItem(objective.Title, $"rating stays {objective.ManagerRating}/5")], message, version: objective.Version);

        return Ok(await ToDtoAsync(objective.Id));
    }

    [HttpPut("objectives/{id:int}/signoff")]
    public async Task<IActionResult> SignOffObjectiveRating(int id)
    {
        var employeeCode = await GetMyEmployeeCodeAsync();
        if (employeeCode == null) return Unauthorized();

        var objective = await _context.Objectives
            .Where(o => o.Id == id && o.EmployeeCode == employeeCode)
            .InEvaluationSets(_context, await EvaluationYearIdAsync())
            .FirstOrDefaultAsync();

        if (objective == null)
            return NotFound(new { title = "Objective not found" });

        if (objective.EvaluationStatus != EvaluationStatus.AwaitingEmployeeResponse)
            return BadRequest(new { title = "There is nothing to sign off on right now" });

        objective.EvaluationStatus = EvaluationStatus.Resolved;
        objective.UpdatedAt = DateTime.UtcNow; // newest activity first in My Team / Team Evaluations
        _context.HistoryEntries.Add(new HistoryEntry
        {
            EmployeeCode = employeeCode,
            ObjectiveId = objective.Id,
            ObjectiveTitle = objective.Title,
            Action = HistoryAction.EmployeeSignedOff,
            ActorEmployeeCode = employeeCode,
            CreatedAt = DateTime.UtcNow,
        });
        await _context.SaveChangesAsync();
        _emails.Notify(PerformanceEmailKind.SignedOff, employeeCode, employeeCode,
            [new PerformanceEmailItem(objective.Title, $"final rating {objective.ManagerRating}/5")], version: objective.Version);
        return Ok(await ToDtoAsync(objective.Id));
    }

    [HttpPut("objectives/{id:int}/request-review")]
    public async Task<IActionResult> RequestReviewOnObjectiveRating(int id, EmployeeReviewRequestDto dto)
    {
        var employeeCode = await GetMyEmployeeCodeAsync();
        if (employeeCode == null) return Unauthorized();

        if (string.IsNullOrWhiteSpace(dto.Message))
            return BadRequest(new { title = "Please write a message explaining what you'd like reviewed" });

        var objective = await _context.Objectives
            .Where(o => o.Id == id && o.EmployeeCode == employeeCode)
            .InEvaluationSets(_context, await EvaluationYearIdAsync())
            .FirstOrDefaultAsync();

        if (objective == null)
            return NotFound(new { title = "Objective not found" });

        if (objective.EvaluationStatus != EvaluationStatus.AwaitingEmployeeResponse)
            return BadRequest(new { title = "There is nothing to ask for review on right now" });

        objective.EmployeeReviewMessage = dto.Message.Trim();
        objective.EvaluationStatus = EvaluationStatus.PendingManagerReview;
        objective.UpdatedAt = DateTime.UtcNow; // newest activity first in My Team / Team Evaluations

        _context.HistoryEntries.Add(new HistoryEntry
        {
            EmployeeCode = employeeCode,
            ObjectiveId = objective.Id,
            ObjectiveTitle = objective.Title,
            Action = HistoryAction.EmployeeRequestedReview,
            ActorEmployeeCode = employeeCode,
            Note = dto.Message.Trim(),
            CreatedAt = DateTime.UtcNow,
        });
        await _context.SaveChangesAsync();
        _emails.Notify(PerformanceEmailKind.ReviewRequested, employeeCode, employeeCode,
            [new PerformanceEmailItem(objective.Title, $"your rating {objective.ManagerRating}/5")], dto.Message.Trim(), version: objective.Version);

        return Ok(await ToDtoAsync(objective.Id));
    }

    // averageGap is null when no objective has both ratings yet (objectiveCount = 0)
    public sealed record TeamRatingGapDto(double? AverageGap, int ObjectiveCount);
}
