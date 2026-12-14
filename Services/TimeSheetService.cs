using PerformanceApi.Data;
using System.Data;
using Microsoft.EntityFrameworkCore;
using TimeSheetSystem.Dtos;
using TimeSheetSystem.Models;
using TimeSheetSystem.Exceptions;

namespace TimeSheetSystem.Services
{
    public class TimeSheetService
    {
        private readonly AppDbContext _db;

        public TimeSheetService(AppDbContext db)
        {
            _db = db;
        }

        // =====================================================================
        // Employee side
        // =====================================================================


        //to show the tasks-projects in the side of the screen
        public async Task<List<MyTaskDto>> GetMyTasks(int EmpID, DateOnly WorkDate)
        {
            DateOnly today = DateOnly.FromDateTime(DateTime.Today);

            List<int> addedIds = await _db.TimesheetEntry
                .Where(e => e.Timesheet!.EmployeeId == EmpID && e.Timesheet.WorkDate == WorkDate)
                .Select(e => e.TaskId)
                .ToListAsync();


            List<AvailableTask> projects = await _db.TaskAssignments
                .Where(a => a.EmployeeId == EmpID && a.Task.IsActive
                    && (a.Task.Project == null || a.Task.Project.IsActive))
                .Select(a => a.Task)
                .OrderByDescending(p => p.EndDate)
                .ToListAsync();


            var result = new List<MyTaskDto>();

            foreach (AvailableTask p in projects)
            {
                bool isEnded = p.EndDate < today;
                bool isAdded = addedIds.Contains(p.Id);

                result.Add(new MyTaskDto(p.Id, p.Name, p.Description, p.StartDate, p.EndDate, isEnded, isAdded));
            }

            return result;
        }

        public async Task<WeekDto> GetWeek(int EmpID, DateOnly WeekStart)
        {
            // the days of this week that the employee already has
            List<TimeSheet> sheets = await _db.Timesheets
                .AsNoTracking()
                .Include(t => t.Entries)
                    .ThenInclude(e => e.Task)
                .Where(t => t.EmployeeId == EmpID && t.WeekStartDate == WeekStart)
                .OrderBy(t => t.WorkDate)
                .ToListAsync();

            // one row for each task used in this week
            Dictionary<int, WeekRowDto> rows = new Dictionary<int, WeekRowDto>();

            foreach (TimeSheet sheet in sheets)
            {
                foreach (TimeSheetEntry entry in sheet.Entries)
                {
                    if (!rows.ContainsKey(entry.TaskId))
                    {
                        rows[entry.TaskId] = new WeekRowDto(
                            entry.TaskId, entry.Task!.Name, new List<WeekCellDto>());
                    }

                    rows[entry.TaskId].Cells.Add(
                        new WeekCellDto(entry.Id, sheet.WorkDate, entry.Minutes));
                }
            }

            int totalMinutes = sheets.Sum(s => s.Entries.Sum(e => e.Minutes));

            // a week with no saved days yet is a draft
            string status = sheets.Count == 0 ? "Draft" : sheets.First().Status;

            return new WeekDto(
                WeekStart, status, totalMinutes,
                rows.Values.OrderBy(r => r.ProjectName).ToList());
        }
        private static bool IsWorkday(DateOnly workDate) =>
            workDate.DayOfWeek is not (DayOfWeek.Friday or DayOfWeek.Saturday);

        private static void ValidateEditableDate(DateOnly workDate)
        {
            if (!IsWorkday(workDate))
                throw new BusinessException("Work days are Sunday to Thursday.");

            if (workDate != DateOnly.FromDateTime(DateTime.Today))
                throw new BusinessException("Timesheet entries can only be changed for today.");
        }

        public async Task<TimeSheetEntry> AddEntry(
            int EmpID, DateOnly WorkDate, int TaskId)
        {
            ValidateEditableDate(WorkDate);
            await using var transaction = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);

            // The employee can only use an assigned task
            AvailableTask? task = await _db.TaskAssignments
                .Where(a => a.TaskId == TaskId && a.EmployeeId == EmpID
                    && a.Task.IsActive && (a.Task.Project == null || a.Task.Project.IsActive))
                .Select(a => a.Task)
                .FirstOrDefaultAsync();

            if (task == null)
                throw new BusinessException("This task is inactive or not assigned to you.");

            // Check whether the task has ended
            if (task.EndDate < DateOnly.FromDateTime(DateTime.Today))
                throw new BusinessException("This task has ended.");

            // Calculate the Sunday of that week
            DateOnly weekStart =
                WorkDate.AddDays(-(int)WorkDate.DayOfWeek);

            List<TimeSheet> week = await _db.Timesheets
                .Where(t => t.EmployeeId == EmpID &&
                            t.WeekStartDate == weekStart)
                .ToListAsync();

            // Check whether the week can be edited
            if (week.Any(t => t.Status != "Draft" &&
                              t.Status != "Rejected"))
                throw new BusinessException(
                    "This week was already submitted and can't be edited.");

            // Find or create the day's timesheet
            TimeSheet? sheet = week.FirstOrDefault(
                t => t.WorkDate == WorkDate);

            if (sheet == null)
            {
                sheet = new TimeSheet
                {
                    EmployeeId = EmpID,
                    WorkDate = WorkDate,
                    WeekStartDate = weekStart
                };

                _db.Timesheets.Add(sheet);
            }

            // Prevent duplicate tasks on the same day
            bool exists = sheet.Id != 0 &&
                await _db.TimesheetEntry.AnyAsync(
                    e => e.TimesheetId == sheet.Id &&
                         e.TaskId == TaskId);

            if (exists)
                throw new BusinessException(
                    "This task is already added to this day.");

            var entry = new TimeSheetEntry
            {
                Timesheet = sheet,
                TaskId = TaskId,
                Minutes = 0
            };

            _db.TimesheetEntry.Add(entry);

            await _db.SaveChangesAsync();
            await transaction.CommitAsync();

            return entry;
        }
        public async Task<List<TimeSheet>> SubmitWeek(DateOnly weekStart, int EmpID)
        {
            if (weekStart.DayOfWeek != DayOfWeek.Sunday)
                throw new BusinessException("The timesheet week must start on Sunday.");

            DateOnly thursday = weekStart.AddDays(4);
            List<TimeSheet> sheets = await _db.Timesheets
                .Include(t => t.Entries)
                .Where(t => t.EmployeeId == EmpID && t.WeekStartDate == weekStart
                    && t.WorkDate >= weekStart && t.WorkDate <= thursday)
                .ToListAsync();

            if (sheets.Any(t => t.Status != "Draft" && t.Status != "Rejected"))
                throw new BusinessException("This week was already submitted.");

            var invalidDays = new List<string>();
            for (int offset = 0; offset < 5; offset++)
            {
                DateOnly day = weekStart.AddDays(offset);
                int minutes = sheets.Where(sheet => sheet.WorkDate == day)
                    .Sum(sheet => sheet.Entries.Sum(entry => entry.Minutes));

                if (minutes != 480)
                    invalidDays.Add($"{day.DayOfWeek} {day:yyyy-MM-dd} ({minutes / 60}h {minutes % 60:D2}m)");
            }

            if (invalidDays.Count > 0)
                throw new BusinessException(
                    $"Each working day must have exactly 8 hours. Check {string.Join(", ", invalidDays)}.");

            DateTime submittedAt = DateTime.Now;
            foreach (TimeSheet sheet in sheets)
            {
                sheet.Status = "Submitted";
                sheet.SubmittedAt = submittedAt;
                sheet.ApprovedBy = null;
                sheet.ReviewedAt = null;
            }

            await _db.SaveChangesAsync();
            return sheets;
        }


        public async Task DeleteEntry(int EntryID, int EmpID)
        {
            await using var transaction = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);

            var entry = await _db.TimesheetEntry
                .Include(e => e.Timesheet)
                .FirstOrDefaultAsync(e => e.Id == EntryID);

            if (entry == null)
                throw new KeyNotFoundException("Timesheet entry not found.");

            if (entry.Timesheet!.EmployeeId != EmpID)
                throw new UnauthorizedAccessException("This timesheet entry belongs to another employee.");

            ValidateEditableDate(entry.Timesheet.WorkDate);

            DateOnly weekStart = entry.Timesheet.WeekStartDate;

            // the week must not be submitted
            bool weekSubmitted = await _db.Timesheets
                .AnyAsync(t => t.EmployeeId == EmpID
                            && t.WeekStartDate == weekStart
                            && t.Status != "Draft" && t.Status != "Rejected");

            if (weekSubmitted)
                throw new BusinessException("This week was already submitted and can't be edited.");

            _db.TimesheetEntry.Remove(entry);
            await _db.SaveChangesAsync();
            await transaction.CommitAsync();
        }

        public async Task<List<WeekHistoryDto>> GetHistory(
            int employeeId, DateOnly? From = null, DateOnly? ToDate = null)
        {
            var today = DateOnly.FromDateTime(DateTime.Today);
            var query = _db.Timesheets
                .AsNoTracking()
                .Include(t => t.Entries)
                    .ThenInclude(e => e.Task)
                .Where(t => t.EmployeeId == employeeId && t.WorkDate <= today);

            if (From.HasValue)
                query = query.Where(t => t.WorkDate >= From.Value);

            if (ToDate.HasValue)
                query = query.Where(t => t.WorkDate <= ToDate.Value);

            var sheets = await query
                .OrderBy(t => t.WorkDate)
                .ToListAsync();

            var weeks = new List<WeekHistoryDto>();

            // 1. Put the days into groups, one group = one week (newest week first)
            var weekGroups = sheets
                .Where(s => IsWorkday(s.WorkDate))
                .GroupBy(s => s.WeekStartDate)
                .OrderByDescending(g => g.Key);

            foreach (var weekGroup in weekGroups)
            {
                var days = new List<DayHistoryDto>();

                // 2. Build one card for each day of this week
                foreach (TimeSheet sheet in weekGroup.OrderBy(s => s.WorkDate))
                {
                    var tasks = new List<TaskDto>();

                    // 3. Add each task of this day
                    foreach (TimeSheetEntry entry in sheet.Entries.OrderBy(e => e.Task!.Name))
                    {
                        tasks.Add(new TaskDto(entry.Id, entry.TaskId, entry.Task!.Name, entry.Minutes));
                    }

                    int dayMinutes = tasks.Sum(t => t.Minutes);
                    days.Add(new DayHistoryDto(sheet.Id, sheet.WorkDate, dayMinutes, tasks));
                }

                // 4. The week's information
                int weekMinutes = days.Sum(d => d.TotalMinutes);
                TimeSheet firstDay = weekGroup.First();                      // all days have the same status
                DateTime? submittedAt = weekGroup.Max(s => s.SubmittedAt);
                DateTime? reviewedAt = weekGroup.Max(s => s.ReviewedAt);

                weeks.Add(new WeekHistoryDto(
                    weekGroup.Key, firstDay.Status, submittedAt, reviewedAt, weekMinutes, days));
            }

            return weeks;
        }

        public async Task SaveDay(int EmpID, DateOnly WorkDate, List<EntryTimeDto> Times)
        {
            ValidateEditableDate(WorkDate);

            // 1. check the numbers the employee typed
            foreach (EntryTimeDto t in Times)
            {
                if (t.Hours < 0 || t.Hours > 8)
                    throw new BusinessException("Hours must be between 0 and 8.");

                if (t.Minutes < 0 || t.Minutes > 59)
                    throw new BusinessException("Minutes must be between 0 and 59.");
            }

            await using var transaction = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);

            // 2. find this employee's sheet for that day, with its entries
            TimeSheet? sheet = await _db.Timesheets
                .Include(t => t.Entries)
                .FirstOrDefaultAsync(t => t.EmployeeId == EmpID && t.WorkDate == WorkDate);

            if (sheet == null)
                throw new BusinessException("There is nothing to save for this day.");

            // 3. the week must not be submitted
            bool weekSubmitted = await _db.Timesheets
                .AnyAsync(t => t.EmployeeId == EmpID
                            && t.WeekStartDate == sheet.WeekStartDate
                            && t.Status != "Draft" && t.Status != "Rejected");

            if (weekSubmitted)
                throw new BusinessException("This week was already submitted and can't be edited.");

            // 4. put the new minutes in each entry
            foreach (EntryTimeDto t in Times)
            {
                TimeSheetEntry? entry = sheet.Entries.FirstOrDefault(e => e.Id == t.EntryId);

                if (entry == null)
                    throw new BusinessException("A task was not found in this day.");

                entry.Minutes = t.Hours * 60 + t.Minutes;
            }

            if (sheet.Entries.Sum(e => e.Minutes) > 480)
                throw new BusinessException("A day can't have more than 8 hours.");

            await _db.SaveChangesAsync();
            await transaction.CommitAsync();
        }

        // =====================================================================
        // Manager side
        // =====================================================================
        private static void ValidateDates(DateOnly startDate, DateOnly endDate)
        {
            if (startDate == default)
                throw new BusinessException("Select a start date.");

            if (startDate < DateOnly.FromDateTime(DateTime.Today))
                throw new BusinessException("Start date must be today or later.");

            if (endDate == default)
                throw new BusinessException("Select an end date.");

            if (endDate <= startDate)
                throw new BusinessException("End date must be after the start date.");
        }

        public async Task<AvailableTask> AddTask(
    string Name,
    string Description,
    DateOnly StartDate,
    DateOnly EndDate,
    int ProjectId,
    int ManagerId)
        {
            if (string.IsNullOrWhiteSpace(Name))
                throw new BusinessException("Task name is required.");

            if (Name.Length > 200)
                throw new BusinessException(
                    "Task name is too long (max 200 characters).");

            if (Description != null && Description.Length > 500)
                throw new BusinessException(
                    "Task description is too long (max 500 characters).");

            ValidateDates(StartDate, EndDate);

            await using var transaction = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);

            var project = await _db.Projects.Where(p => p.Id == ProjectId)
                .Select(p => new
                {
                    p.IsActive,
                    IsAssigned = p.ManagerAssignments.Any(a => a.ManagerId == ManagerId)
                })
                .FirstOrDefaultAsync();

            if (project == null)
                throw new BusinessException("Project not found.");

            if (!project.IsAssigned)
                throw new UnauthorizedAccessException("This project is not assigned to you.");

            if (!project.IsActive)
                throw new BusinessException("This project is inactive.");

            var task = new AvailableTask
            {
                Name = Name.Trim(),
                Description = (Description ?? "").Trim(),
                StartDate = StartDate,
                EndDate = EndDate,
                ProjectId = ProjectId,
                CreatedByManagerId = ManagerId
            };

            _db.AvailableTasks.Add(task);

            await _db.SaveChangesAsync();
            await transaction.CommitAsync();

            return task;
        }

        private IQueryable<AvailableTask> TasksInAssignedProjects(int managerId) =>
            _db.AvailableTasks.Where(t => t.Project != null
                && t.Project.ManagerAssignments.Any(a => a.ManagerId == managerId));

        private IQueryable<AvailableTask> OwnedTasks(int managerId) =>
            TasksInAssignedProjects(managerId).Where(t => t.CreatedByManagerId == managerId);

        private async Task<AvailableTask> GetTaskForChange(int taskId, int managerId)
        {
            var task = await OwnedTasks(managerId).Include(t => t.Project)
                .FirstOrDefaultAsync(t => t.Id == taskId);

            if (task == null)
            {
                if (await _db.AvailableTasks.AnyAsync(t => t.Id == taskId))
                    throw new UnauthorizedAccessException("This task is not available to you.");

                throw new BusinessException("Task not found.");
            }

            if (!task.IsActive || !task.Project!.IsActive)
                throw new BusinessException("This task or its project is inactive.");

            return task;
        }

        private IQueryable<TimeSheetEntry> UnsubmittedEntries() =>
            _db.TimesheetEntry.Where(e => e.Timesheet.Status == "Draft" || e.Timesheet.Status == "Rejected");

        public async Task DeleteTask(int taskId, int managerId)
        {
            await using var transaction = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            var task = await GetTaskForChange(taskId, managerId);

            if (await UnsubmittedEntries().AnyAsync(e => e.TaskId == taskId))
                throw new BusinessException("This task cannot be deleted because employees have unsubmitted timesheet entries associated with it.");

            task.IsActive = false;
            await _db.SaveChangesAsync();
            await transaction.CommitAsync();
        }

        public async Task<List<TaskListItem>> GetTasks(int managerId, int projectId)
        {
            if (!await _db.ProjectManagerAssignments
                    .AnyAsync(a => a.ManagerId == managerId && a.ProjectId == projectId))
                throw new UnauthorizedAccessException("This project is not assigned to you.");

            var today = DateOnly.FromDateTime(DateTime.Today);

            return await TasksInAssignedProjects(managerId)
                .AsNoTracking()
                .Where(t => t.ProjectId == projectId)
                .OrderByDescending(t => t.EndDate)
                .ThenBy(t => t.Id)
                .Select(t => new TaskListItem(
                    t.Id,
                    t.Name,
                    t.Description,
                    t.StartDate,
                    t.EndDate,
                    t.EndDate < today,
                    t.ProjectId,
                    t.Project!.Name,
                    t.CreatedByManagerId,
                    _db.Users.Where(u => u.Id == t.CreatedByManagerId)
                        .Select(u => u.FullName).FirstOrDefault(),
                    t.IsActive && t.Project!.IsActive,
                    t.CreatedByManagerId == managerId))
                .ToListAsync();
        }

        public async Task<List<int>> GetAssignedEmployeeIds(int taskId, int managerId)
        {
            await GetTaskForChange(taskId, managerId);
            var ownedTasks = OwnedTasks(managerId);

            return await _db.TaskAssignments
                .AsNoTracking()
                .Where(a => a.TaskId == taskId && ownedTasks.Any(t => t.Id == a.TaskId))
                .Select(a => a.EmployeeId)
                .Distinct()
                .ToListAsync();
        }

        public async Task AssignTask(int TaskId, List<int> EmployeeIds, int ManagerId)
        {
            await using var transaction = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);

            var task = await GetTaskForChange(TaskId, ManagerId);

            var today = DateOnly.FromDateTime(DateTime.Today);
            if (task.StartDate > today)
                throw new BusinessException("This task has not started. It can't be assigned.");

            if (task.EndDate < today)
                throw new BusinessException("This task has ended. It can't be assigned.");

            // skip employees who already have this task
            List<int> already = await _db.TaskAssignments
                .Where(a => a.TaskId == TaskId && EmployeeIds.Contains(a.EmployeeId))
                .Select(a => a.EmployeeId)
                .ToListAsync();

            foreach (int id in EmployeeIds.Distinct().Except(already))
            {
                _db.TaskAssignments.Add(new TaskAssignment
                {
                    TaskId = TaskId,
                    EmployeeId = id,
                    AssignedBy = ManagerId
                });
            }

            await _db.SaveChangesAsync();
            await transaction.CommitAsync();
        }

        public async Task<List<SubmittedWeekDto>> GetSubmittedWeeks(string Status = "Submitted")
        {
            // all the days with this status, with their entries (to add the minutes)
            List<TimeSheet> sheets = await _db.Timesheets
                .AsNoTracking()
                .Include(t => t.Entries)
                .Where(t => t.Status == Status)
                .ToListAsync();

            var weeks = new List<SubmittedWeekDto>();

            // one group = the days of one employee in one week
            var groups = sheets
                .GroupBy(s => new { s.EmployeeId, s.WeekStartDate })
                .OrderByDescending(g => g.Max(s => s.SubmittedAt));

            foreach (var group in groups)
            {
                int totalMinutes = group.Sum(s => s.Entries.Sum(e => e.Minutes));
                DateTime? submittedAt = group.Max(s => s.SubmittedAt);   // the latest submitted date

                weeks.Add(new SubmittedWeekDto(
                    group.Key.EmployeeId, group.Key.WeekStartDate, Status, submittedAt, totalMinutes));
            }

            return weeks;
        }

        public Task ApproveWeek(int EmployeeId, DateOnly WeekStart, int ManagerId)
            => ReviewWeek(EmployeeId, WeekStart, ManagerId, "Approved");

        public Task RejectWeek(int EmployeeId, DateOnly WeekStart, int ManagerId)
            => ReviewWeek(EmployeeId, WeekStart, ManagerId, "Rejected");   // both call the same method

        private async Task ReviewWeek(int EmployeeId, DateOnly WeekStart, int ManagerId, string NewStatus)
        {
            List<TimeSheet> sheets = await _db.Timesheets
                .Where(t => t.EmployeeId == EmployeeId && t.WeekStartDate == WeekStart)
                .ToListAsync();

            if (sheets.Count == 0)
                throw new InvalidOperationException("Timesheet not found.");

            // only a week waiting for review can be approved or rejected
            if (sheets.Any(t => t.Status != "Submitted"))
                throw new InvalidOperationException("This week is not waiting for review.");

            foreach (TimeSheet sheet in sheets)
            {
                sheet.Status = NewStatus;
                sheet.ApprovedBy = ManagerId;      // the manager who made the decision
                sheet.ReviewedAt = DateTime.Now;
            }

            await _db.SaveChangesAsync();
        }

      public async Task<List<EmployeeDto>> GetEmployees()
{
    return await _db.Users
        .Where(u => u.IsActive)
        .Select(u => new EmployeeDto(u.Id, u.FullName))
        .ToListAsync();
}

        public async Task<List<ManagerDto>> GetManagers(int projectManagerId)
        {
            var projectManagerCode = await _db.Users
                .Where(user => user.Id == projectManagerId && user.IsActive)
                .Select(user => user.EmployeeCode)
                .SingleOrDefaultAsync();

            if (projectManagerCode == null)
                return new List<ManagerDto>();

            // Engineering managers must report to this Project Manager and have active direct reports.
            return await _db.Users
                .Where(user => user.Id != projectManagerId && user.IsActive &&
                    user.ProjectManagerCode == projectManagerCode &&
                    user.Department != null && user.Department.Name == "Engineering" &&
                    _db.Users.Any(report => report.ManagerCode == user.EmployeeCode &&
                        report.IsActive && report.Id != user.Id))
                .OrderBy(user => user.FullName)
                .Select(user => new ManagerDto(user.Id, user.FullName))
                .ToListAsync();
        }

        private IQueryable<Project> OwnedActiveProjects(int projectManagerId) =>
            _db.Projects.Where(project => project.CreatedBy == projectManagerId && project.IsActive);

        private async Task EnsureOwnedActiveProject(int projectId, int projectManagerId)
        {
            if (!await OwnedActiveProjects(projectManagerId).AnyAsync(project => project.Id == projectId))
                throw new KeyNotFoundException("Project not found.");
        }

        public async Task<List<int>> GetAssignedManagers(int projectId, int projectManagerId)
        {
            await EnsureOwnedActiveProject(projectId, projectManagerId);
            return await _db.ProjectManagerAssignments
                .Where(assignment => assignment.ProjectId == projectId)
                .Select(assignment => assignment.ManagerId)
                .ToListAsync();
        }
        public async Task<List<ProjectListItem>> GetMyProjects(int ManagerId)
        {
            return await _db.ProjectManagerAssignments
                .AsNoTracking()
                .Where(a => a.ManagerId == ManagerId && a.Project.IsActive)
                .Select(a => new ProjectListItem(
                    a.Project.Id,
                    a.Project.Name,
                    a.Project.Description,
                    a.Project.TotalHours,
                    a.Project.IsActive,
                    a.Project.StartDate,
                    a.Project.EndDate))
                .ToListAsync();
        }
        public async Task<Project> AddProject(
    string Name, string Description, decimal TotalHours, DateOnly StartDate, DateOnly EndDate, int ProjectManagerId)
        {
            if (string.IsNullOrWhiteSpace(Name))
                throw new BusinessException("Project name is required.");

            if (Name.Length > 200)
                throw new BusinessException("Project name is too long.");

            if (Description != null && Description.Length > 500)
                throw new BusinessException("Description is too long.");

            if (TotalHours <= 0)
                throw new BusinessException("Total hours must be greater than zero.");

            ValidateDates(StartDate, EndDate);

            var project = new Project
            {
                Name = Name.Trim(),
                Description = (Description ?? "").Trim(),
                TotalHours = TotalHours,
                StartDate = StartDate,
                EndDate = EndDate,
                CreatedBy = ProjectManagerId
            };

            _db.Projects.Add(project);

            await _db.SaveChangesAsync();

            return project;
        }
        public async Task DeleteProject(int projectId, int projectManagerId)
        {
            await using var transaction = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            var project = _db.Projects.Where(p => p.Id == projectId);
            var ownerId = await project.Select(p => (int?)p.CreatedBy).SingleOrDefaultAsync();
            if (ownerId is null)
                throw new KeyNotFoundException();

            if (ownerId != projectManagerId)
                throw new UnauthorizedAccessException();

            if (await UnsubmittedEntries().AnyAsync(e => e.Task.ProjectId == projectId))
                throw new BusinessException("This project cannot be deleted because employees have unsubmitted timesheet entries associated with its tasks.");

            await project.Where(p => p.CreatedBy == projectManagerId && p.IsActive)
                .ExecuteUpdateAsync(setters => setters.SetProperty(p => p.IsActive, false));
            await _db.AvailableTasks.Where(t => t.ProjectId == projectId && t.IsActive)
                .ExecuteUpdateAsync(setters => setters.SetProperty(t => t.IsActive, false));
            await transaction.CommitAsync();
        }

        public async Task<List<ProjectListItem>> GetProjects(int projectManagerId)
        {
            return await OwnedActiveProjects(projectManagerId)
                .AsNoTracking()
                .OrderByDescending(p => p.CreatedAt)
                .Select(p => new ProjectListItem(
                    p.Id,
                    p.Name,
                    p.Description,
                    p.TotalHours,
                    p.IsActive,
                    p.StartDate,
                    p.EndDate))
                .ToListAsync();
        }

        public async Task AssignProject(
    int ProjectId, List<int> ManagerIds, int ProjectManagerId)
        {
            await using var transaction = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);

            await EnsureOwnedActiveProject(ProjectId, ProjectManagerId);

            if (ManagerIds == null || ManagerIds.Count == 0)
                throw new BusinessException("Select at least one manager.");

            var managers = await GetManagers(ProjectManagerId);

            if (ManagerIds.Any(id => !managers.Any(m => m.Id == id)))
                throw new BusinessException("You can only assign projects to managers who report to you.");

            // Find managers already assigned to this project

            List<int> already = await _db.ProjectManagerAssignments
                .Where(a => a.ProjectId == ProjectId
                         && ManagerIds.Contains(a.ManagerId))
                .Select(a => a.ManagerId)
                .ToListAsync();

            // Assign only new managers

            foreach (int id in ManagerIds.Distinct().Except(already))
            {
                _db.ProjectManagerAssignments.Add(
                    new ProjectManagerAssignment
                    {
                        ProjectId = ProjectId,
                        ManagerId = id,
                        AssignedBy = ProjectManagerId
                    });
            }

            await _db.SaveChangesAsync();
            await transaction.CommitAsync();
        }

        public async Task RemoveManagerAssignment(int projectId, int managerId, int projectManagerId)
        {
            await using var transaction = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            await EnsureOwnedActiveProject(projectId, projectManagerId);

            await _db.ProjectManagerAssignments
                .Where(assignment => assignment.ProjectId == projectId && assignment.ManagerId == managerId)
                .ExecuteDeleteAsync();

            await transaction.CommitAsync();
        }
    }
}
