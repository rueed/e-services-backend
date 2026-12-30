using Microsoft.AspNetCore.Mvc;
using PerformanceApi.Data;
using PerformanceApi.Authorization;
using PerformanceApi.Dtos;
using PerformanceApi.Models;
using PerformanceApi.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Authorization;
namespace PerformanceApi.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize(Policy = ServiceEnabledRequirement.PerformancePolicy)]
public class ObjectivesController : ControllerBase
{
    private readonly AppDbContext _context;
    private readonly PerformanceEmailNotifier _emails;

    private const int MinObjectives = ObjectiveCycle.MinObjectives;

    public ObjectivesController(AppDbContext context, PerformanceEmailNotifier emails)
    {
        _context = context;
        _emails = emails;
    }

    // Weights: each objective counts 1-100%, and the objectives sent together for approval
    // add up to 100% at most. Checked per objective when it is saved, and as a total when
    // the set is submitted (drafts are saved one by one, so the total can only be checked then).
    private static string? WeightError(int? weight) =>
        weight is null or < 1 or > 100 ? "Give each objective a weight between 1% and 100%." : null;

    private static string? TotalWeightError(IReadOnlyCollection<Objective> objectives)
    {
        if (objectives.Any(o => o.Weight == null))
            return "Every objective needs a weight before you send it.";
        var total = objectives.Sum(o => o.Weight!.Value);
        return total > 100 ? $"Your objectives add up to {total}%. The total weight can't be more than 100%." : null;
    }

    // each objective with its description and period, for the email's objectives list
    private static IEnumerable<PerformanceEmailItem> Titles(IEnumerable<Objective> objectives) =>
        objectives.OrderBy(o => o.Id).Select(o => new PerformanceEmailItem(o.Title, o.Weight == null ? null : $"{o.Weight}%",
            string.IsNullOrWhiteSpace(o.Description) ? null : o.Description,
            string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:d MMM yyyy} – {1:d MMM yyyy}", o.StartDate, o.EndDate)));

    // the version of a batch (all objectives in one action share it); version 2+ is named in the email
    private static int VersionOf(IEnumerable<Objective> objectives) =>
        objectives.Select(o => o.Version).DefaultIfEmpty(1).Max();

    // GET api/objectives/cycle -> the current performance year and where I stand in it
    // { year: { id, name, startDate, endDate } | null, version, canRevise, assessmentStarted }
    [HttpGet("cycle")]
    public async Task<IActionResult> GetCycle()
    {
        var employeeCode = await GetMyEmployeeCodeAsync();
        if (employeeCode == null) return Unauthorized();

        var state = await ObjectiveCycle.StateAsync(_context, employeeCode);
        return Ok(new
        {
            year = state.Year == null ? null : new
            {
                state.Year.Id, state.Year.Name, state.Year.StartDate, state.Year.EndDate,
            },
            version = state.Version,
            canRevise = state.CanRevise,
            // the year's self-assessment window opened: approved objectives can't be revised any more
            assessmentStarted = state.AssessmentStarted,
        });
    }

    [HttpPost]
    public async Task<IActionResult> Create(CreateObjectiveDto dto)
    {
        var employeeCode = await GetMyEmployeeCodeAsync();
        if (employeeCode == null) return Unauthorized();

        // a new objective goes into the current year: into the version being written, or it
        // starts the next version when the latest one was approved ("Revise")
        var state = await ObjectiveCycle.StateAsync(_context, employeeCode);
        if (state.Year == null)
            return BadRequest(new { title = "No performance year is open today. HR has to set one up first." });
        if (state.WriteVersion == null)
            return BadRequest(new { title = "You already submitted your objectives, so you cannot add new ones" });
        if (WeightError(dto.Weight) is { } weightError) return BadRequest(new { title = weightError });

        var objective = new Objective
        {
            PerformanceYearId = state.Year.Id,
            Version = state.WriteVersion.Value,
            Title = dto.Title,
            Description = dto.Description,
            StartDate = dto.StartDate,
            EndDate = dto.EndDate,
            Weight = dto.Weight,
            EmployeeCode = employeeCode,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        _context.Objectives.Add(objective);
        
        await _context.SaveChangesAsync();
        
        _context.HistoryEntries.Add(new HistoryEntry
        {
            EmployeeCode = employeeCode,
            ObjectiveId = objective.Id,
            ObjectiveTitle = objective.Title,
            Action = HistoryAction.Created,
            ActorEmployeeCode = employeeCode,
            CreatedAt = DateTime.UtcNow,
        });
        await _context.SaveChangesAsync();

        return Ok(await ToDtoAsync(objective.Id));
    }

    [HttpPut("{id}")]
    public async Task<IActionResult> Update(int id, CreateObjectiveDto dto)
    {
        var employeeCode = await GetMyEmployeeCodeAsync();
        if (employeeCode == null) return Unauthorized();

        var objective = await _context.Objectives
            .FirstOrDefaultAsync(o => o.Id == id && o.EmployeeCode == employeeCode);

        if (objective == null)
            return NotFound();

        if (objective.Status != ObjectiveStatus.Draft &&
            objective.Status != ObjectiveStatus.Rejected)
            return BadRequest(new { title = "Only Draft or Rejected objectives can be edited" });
        if (WeightError(dto.Weight) is { } weightError) return BadRequest(new { title = weightError });

        objective.Title = dto.Title;
        objective.Description = dto.Description;
        objective.StartDate = dto.StartDate;
        objective.EndDate = dto.EndDate;
        objective.Weight = dto.Weight;
        objective.UpdatedAt = DateTime.UtcNow;

        await _context.SaveChangesAsync();
        return Ok(await ToDtoAsync(objective.Id));
    }

    [HttpGet("mine")]
    public async Task<IActionResult> GetMine()
    {
        var employeeCode = await GetMyEmployeeCodeAsync();
        if (employeeCode == null) return Unauthorized();
        var objectives = await _context.Objectives
            .Where(o => o.EmployeeCode == employeeCode)
            .InCurrentSets(_context)
            .Select(ObjectiveDto.Projection)
            .ToListAsync();
        return Ok(objectives);
    }

    [HttpPost("submit-drafts")]
    [Authorize(Policy = ServiceSubmissionRequirement.PerformancePolicy)]
    public async Task<IActionResult> SubmitDrafts(SubmitObjectivesDto dto)
    {
        var employeeCode = await GetMyEmployeeCodeAsync();
        if (employeeCode == null) return Unauthorized();

        var alreadySubmitted = await _context.Objectives
            .Where(o => o.EmployeeCode == employeeCode)
            .InCurrentSets(_context)
            .AnyAsync(o => o.Status != ObjectiveStatus.Draft);
        if (alreadySubmitted)
            return BadRequest(new { title = "You already submitted your objectives" });

        var ids = dto.Ids.Distinct().ToList();
        if (ids.Count < MinObjectives)
            return BadRequest(new { title = $"You need at least {MinObjectives} objectives to submit" });

        var chosen = await _context.Objectives
            .Where(o => o.EmployeeCode == employeeCode && ids.Contains(o.Id) && o.Status == ObjectiveStatus.Draft)
            .InCurrentSets(_context)
            .ToListAsync();

        if (chosen.Count != ids.Count)
            return BadRequest(new { title = "Some of the objectives were not found" });
        if (TotalWeightError(chosen) is { } totalError) return BadRequest(new { title = totalError });

        foreach (var objective in chosen)
        {
            objective.Status = ObjectiveStatus.PendingApproval;
            objective.RejectionReason = null;
            objective.UpdatedAt = DateTime.UtcNow;

            _context.HistoryEntries.Add(new HistoryEntry
            {
                EmployeeCode = employeeCode,
                ObjectiveId = objective.Id,
                ObjectiveTitle = objective.Title,
                Action = HistoryAction.Submitted,
                ActorEmployeeCode = employeeCode,
                CreatedAt = DateTime.UtcNow,
            });
        }

        await _context.SaveChangesAsync();
        // one email to the manager for the whole batch (sent in the background, never fails the request)
        _emails.Notify(PerformanceEmailKind.ObjectivesSubmitted, employeeCode, employeeCode, Titles(chosen), version: VersionOf(chosen));
        return Ok(await _context.Objectives
            .Where(o => o.EmployeeCode == employeeCode && ids.Contains(o.Id))
            .Select(ObjectiveDto.Projection)
            .ToListAsync());
    }

    [HttpPost("resubmit-rejected")]
    [Authorize(Policy = ServiceSubmissionRequirement.PerformancePolicy)]
    public async Task<IActionResult> ResubmitRejected()
    {
        var employeeCode = await GetMyEmployeeCodeAsync();
        if (employeeCode == null) return Unauthorized();

        var rejected = await _context.Objectives
            .Where(o => o.EmployeeCode == employeeCode && o.Status == ObjectiveStatus.Rejected)
            .InCurrentSets(_context)
            .ToListAsync();

        if (rejected.Count == 0)
            return BadRequest(new { title = "You have no rejected objectives to resubmit" });
        if (TotalWeightError(rejected) is { } totalError) return BadRequest(new { title = totalError });

        foreach (var objective in rejected)
        {
            objective.Status = ObjectiveStatus.PendingApproval;
            objective.RejectionReason = null;
            objective.UpdatedAt = DateTime.UtcNow;

            _context.HistoryEntries.Add(new HistoryEntry
            {
                EmployeeCode = employeeCode,
                ObjectiveId = objective.Id,
                ObjectiveTitle = objective.Title,
                Action = HistoryAction.Submitted,
                ActorEmployeeCode = employeeCode,
                CreatedAt = DateTime.UtcNow,
            });
        }

        await _context.SaveChangesAsync();
        _emails.Notify(PerformanceEmailKind.ObjectivesResubmitted, employeeCode, employeeCode, Titles(rejected), version: VersionOf(rejected));
        return Ok();
    }

    [HttpGet("team")]
    [Authorize(Policy = "Manager")]
    public async Task<IActionResult> GetTeam()
    {
        var managerCode = await GetMyEmployeeCodeAsync();
        if (managerCode == null) return Unauthorized();

        var list = await _context.Objectives
            .Where(o => o.User!.ManagerCode == managerCode && o.User.IsActive)
            .InCurrentSets(_context)
            .OrderByDescending(o => o.CreatedAt)
            .Select(ObjectiveDto.Projection)
            .ToListAsync();

        return Ok(list);
    }

    [HttpPost("team/{userId:int}/approve")]
    [Authorize(Policy = "Manager")]
    public async Task<IActionResult> ApproveTeamMember(int userId)
    {
        var managerCode = await GetMyEmployeeCodeAsync();
        var employeeCode = managerCode == null ? null : await TeamMemberCodeAsync(userId, managerCode);
        if (managerCode == null || employeeCode == null)
            return NotFound(new { title = "This employee is not in your team" });

        var pending = await _context.Objectives
            .Where(o => o.EmployeeCode == employeeCode && o.Status == ObjectiveStatus.PendingApproval)
            .InCurrentSets(_context)
            .ToListAsync();

        if (pending.Count == 0)
            return BadRequest(new { title = "This employee has no objectives waiting for approval" });

        foreach (var objective in pending)
        {
            objective.Status = ObjectiveStatus.Approved;
            objective.RejectionReason = null;
            objective.ReviewedByEmployeeCode = managerCode;
            objective.UpdatedAt = DateTime.UtcNow;

            _context.HistoryEntries.Add(new HistoryEntry
            {
                EmployeeCode = employeeCode,
                ObjectiveId = objective.Id,
                ObjectiveTitle = objective.Title,
                Action = HistoryAction.Approved,
                ActorEmployeeCode = managerCode,
                CreatedAt = DateTime.UtcNow,
            });
        }

        await _context.SaveChangesAsync();
        _emails.Notify(PerformanceEmailKind.ObjectivesApproved, employeeCode, managerCode, Titles(pending), version: VersionOf(pending));
        return Ok();
    }

    [HttpPost("team/{userId:int}/reject")]
    [Authorize(Policy = "Manager")]
    public async Task<IActionResult> RejectTeamMember(int userId, RejectTeamMemberDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.Reason))
            return BadRequest(new { title = "Please write the reason for rejecting" });

        var managerCode = await GetMyEmployeeCodeAsync();
        var employeeCode = managerCode == null ? null : await TeamMemberCodeAsync(userId, managerCode);
        if (managerCode == null || employeeCode == null)
            return NotFound(new { title = "This employee is not in your team" });

        var pending = await _context.Objectives
            .Where(o => o.EmployeeCode == employeeCode && o.Status == ObjectiveStatus.PendingApproval)
            .InCurrentSets(_context)
            .ToListAsync();

        if (pending.Count == 0)
            return BadRequest(new { title = "This employee has no objectives waiting for approval" });

        foreach (var objective in pending)
        {
            objective.Status = ObjectiveStatus.Rejected;
            objective.RejectionReason = dto.Reason.Trim();
            objective.ReviewedByEmployeeCode = managerCode;
            objective.UpdatedAt = DateTime.UtcNow;

            _context.HistoryEntries.Add(new HistoryEntry
            {
                EmployeeCode = employeeCode,
                ObjectiveId = objective.Id,
                ObjectiveTitle = objective.Title,
                Action = HistoryAction.Rejected,
                ActorEmployeeCode = managerCode,
                Note = dto.Reason.Trim(),
                CreatedAt = DateTime.UtcNow,
            });
        }

        await _context.SaveChangesAsync();
        _emails.Notify(PerformanceEmailKind.ObjectivesRejected, employeeCode, managerCode, Titles(pending), dto.Reason.Trim(), VersionOf(pending));
        return Ok();
    }

    // The route still takes the employee's numeric id (that is what the frontend sends);
    // it is turned into their EmployeeCode, which is what the tables store.
    // Returns null when the employee is not an active member of this manager's team.
    private Task<string?> TeamMemberCodeAsync(int employeeId, string managerCode) =>
        _context.Users
            .Where(u => u.Id == employeeId && u.ManagerCode == managerCode && u.IsActive)
            .Select(u => u.EmployeeCode)
            .FirstOrDefaultAsync();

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
}
