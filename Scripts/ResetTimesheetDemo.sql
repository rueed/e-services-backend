-- Destructive to Timesheet data only. Run with sqlcmd -E -b against local e_servicesDB.
-- This recreates the fixed December 2, 2026 demo snapshot on each run.
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET TRANSACTION ISOLATION LEVEL SERIALIZABLE;

IF DB_NAME() <> N'e_servicesDB' OR ISNULL(CONVERT(int, SERVERPROPERTY('IsLocalDB')), 0) <> 1
    THROW 50000, 'This reset requires the local e_servicesDB LocalDB instance.', 1;

DECLARE @Now datetime2 = SYSDATETIME();
DECLARE @Today date = CAST(SYSUTCDATETIME() AT TIME ZONE 'UTC' AT TIME ZONE 'Jordan Standard Time' AS date);
IF @Today < '20261202'
    THROW 50001, 'This snapshot would create future entries before December 2, 2026.', 1;

DECLARE @Managers table (
    Code nvarchar(50) PRIMARY KEY, FullName nvarchar(200), ProjectName nvarchar(200),
    Description nvarchar(500), UserId int, ProjectId int
);
INSERT @Managers (Code, FullName, ProjectName, Description) VALUES
    (N'EMP003', N'Manager Demo', N'Employee Management System',
     N'Development and implementation of an employee management system.'),
    (N'EMP004', N'Sara Manager', N'Performance Management System',
     N'Development and implementation of a performance management system.');

DECLARE @Employees table (Code nvarchar(50) PRIMARY KEY, FullName nvarchar(200), ManagerCode nvarchar(50), UserId int);
INSERT @Employees (Code, FullName, ManagerCode) VALUES
    (N'EMP005', N'Noor Ahmad', N'EMP003'), (N'EMP006', N'Maya Saleh', N'EMP003'),
    (N'EMP007', N'Omar Khalil', N'EMP003'), (N'EMP008', N'Lina Haddad', N'EMP003'),
    (N'EMP009', N'Khaled Nasser', N'EMP004'), (N'EMP010', N'Huda Yousef', N'EMP004'),
    (N'EMP011', N'Yazan Obeidat', N'EMP004');

DECLARE @Tasks table (ManagerCode nvarchar(50), Name nvarchar(200), Description nvarchar(500), TaskId int,
                      PRIMARY KEY (ManagerCode, Name));
INSERT @Tasks (ManagerCode, Name, Description) VALUES
    (N'EMP003', N'Frontend Development', N'Build employee screens and forms.'),
    (N'EMP003', N'Backend Development', N'Build employee management APIs and business logic.'),
    (N'EMP004', N'Database Development', N'Build and validate performance data structures.'),
    (N'EMP004', N'System Testing', N'Test evaluation and reporting workflows.');

DECLARE @Weeks table (WeekStart date PRIMARY KEY, Status nvarchar(10), Workdays int,
                      SubmittedAt datetime2, ReviewedAt datetime2);
INSERT @Weeks VALUES
    ('20261108', N'Approved', 5, '2026-11-12T17:00:00', '2026-11-12T18:00:00'),
    ('20261115', N'Submitted', 5, '2026-11-19T17:00:00', NULL),
    ('20261122', N'Submitted', 5, '2026-11-26T17:00:00', NULL),
    ('20261129', N'Draft', 4, NULL, NULL);

DECLARE @Counts table (SortOrder int, TableName sysname, Deleted int, Inserted int);
DECLARE @Days table (EmployeeId int, WorkDate date, WeekStart date, Status nvarchar(10),
                     SubmittedAt datetime2, ReviewedAt datetime2, ApprovedBy int,
                     PRIMARY KEY (EmployeeId, WorkDate));

BEGIN TRY
    BEGIN TRANSACTION;

    DECLARE @Scope table (Id int PRIMARY KEY);
    INSERT @Scope VALUES (OBJECT_ID(N'dbo.TimesheetEntry')), (OBJECT_ID(N'dbo.Timesheets')),
        (OBJECT_ID(N'dbo.TaskAssignments')), (OBJECT_ID(N'dbo.AvailableTasks')),
        (OBJECT_ID(N'dbo.ProjectManagerAssignments')), (OBJECT_ID(N'dbo.Projects'));

    IF EXISTS (
        SELECT 1 FROM sys.foreign_keys f JOIN @Scope s ON s.Id = f.referenced_object_id
        WHERE f.parent_object_id NOT IN (SELECT Id FROM @Scope)
    ) OR EXISTS (
        SELECT 1 FROM sys.triggers t JOIN @Scope s ON s.Id = t.parent_id WHERE t.is_disabled = 0
    )
        THROW 50002, 'Unexpected inbound relationships or triggers could affect data outside the reset.', 1;

    IF EXISTS (
        SELECT 1 FROM sys.foreign_keys f JOIN @Scope s ON s.Id = f.parent_object_id
        WHERE f.is_disabled = 1 OR f.is_not_trusted = 1
    )
        THROW 50003, 'Timesheet foreign keys must be enabled and trusted.', 1;

    UPDATE m SET UserId = u.Id
    FROM @Managers m JOIN dbo.Users u ON u.EmployeeCode = m.Code AND u.FullName = m.FullName AND u.IsActive = 1;

    UPDATE e SET UserId = u.Id
    FROM @Employees e JOIN dbo.Users u ON u.EmployeeCode = e.Code AND u.FullName = e.FullName
        AND u.ManagerCode = e.ManagerCode AND u.IsActive = 1;

    IF EXISTS (SELECT 1 FROM @Managers WHERE UserId IS NULL)
       OR EXISTS (SELECT 1 FROM @Employees WHERE UserId IS NULL)
       OR EXISTS (
           SELECT 1 FROM dbo.Users u JOIN @Managers m ON m.Code = u.ManagerCode
           WHERE u.IsActive = 1 AND u.Id <> m.UserId AND u.Id NOT IN (SELECT UserId FROM @Employees)
       )
        THROW 50004, 'The active managers and their direct reports do not match the requested roster.', 1;

    IF EXISTS (SELECT 1 FROM dbo.Users WHERE ManagerCode = N'EMP005' AND IsActive = 1 AND EmployeeCode <> N'EMP005')
        THROW 50005, 'Noor has an active direct report and would satisfy the Manager policy.', 1;

    DECLARE @UsersBefore varbinary(32) = HASHBYTES('SHA2_256',
        (SELECT * FROM dbo.Users ORDER BY Id FOR JSON PATH, INCLUDE_NULL_VALUES));

    INSERT @Days
    SELECT e.UserId, DATEADD(day, d.OffsetDays, w.WeekStart), w.WeekStart, w.Status,
           w.SubmittedAt, w.ReviewedAt, CASE WHEN w.Status = N'Approved' THEN m.UserId END
    FROM @Employees e JOIN @Managers m ON m.Code = e.ManagerCode
    CROSS JOIN @Weeks w CROSS JOIN (VALUES (0), (1), (2), (3), (4)) d(OffsetDays)
    WHERE d.OffsetDays < w.Workdays;

    DELETE FROM dbo.TimesheetEntry;
    INSERT @Counts VALUES (1, N'TimesheetEntry', @@ROWCOUNT, 0);
    DELETE FROM dbo.Timesheets;
    INSERT @Counts VALUES (2, N'Timesheets', @@ROWCOUNT, 0);
    DELETE FROM dbo.TaskAssignments;
    INSERT @Counts VALUES (3, N'TaskAssignments', @@ROWCOUNT, 0);
    DELETE FROM dbo.AvailableTasks;
    INSERT @Counts VALUES (4, N'AvailableTasks', @@ROWCOUNT, 0);
    DELETE FROM dbo.ProjectManagerAssignments;
    INSERT @Counts VALUES (5, N'ProjectManagerAssignments', @@ROWCOUNT, 0);
    DELETE FROM dbo.Projects;
    INSERT @Counts VALUES (6, N'Projects', @@ROWCOUNT, 0);

    INSERT dbo.Projects (Name, Description, TotalHours, StartDate, EndDate, CreatedBy, CreatedAt, IsActive)
    SELECT ProjectName, Description, 1000, '20261108', '20261231', UserId, @Now, 1 FROM @Managers;
    UPDATE @Counts SET Inserted = @@ROWCOUNT WHERE TableName = N'Projects';

    UPDATE m SET ProjectId = p.Id FROM @Managers m JOIN dbo.Projects p ON p.CreatedBy = m.UserId AND p.Name = m.ProjectName;

    INSERT dbo.ProjectManagerAssignments (ProjectId, ManagerId, AssignedBy, AssignedAt)
    SELECT ProjectId, UserId, UserId, @Now FROM @Managers;
    UPDATE @Counts SET Inserted = @@ROWCOUNT WHERE TableName = N'ProjectManagerAssignments';

    INSERT dbo.AvailableTasks (Name, Description, StartDate, EndDate, IsActive, CreatedByManagerId, ProjectId)
    SELECT t.Name, t.Description, '20261108', '20261231', 1, m.UserId, m.ProjectId
    FROM @Tasks t JOIN @Managers m ON m.Code = t.ManagerCode;
    UPDATE @Counts SET Inserted = @@ROWCOUNT WHERE TableName = N'AvailableTasks';

    UPDATE t SET TaskId = a.Id FROM @Tasks t JOIN @Managers m ON m.Code = t.ManagerCode
    JOIN dbo.AvailableTasks a ON a.ProjectId = m.ProjectId AND a.Name = t.Name;

    INSERT dbo.TaskAssignments (TaskId, EmployeeId, AssignedBy, AssignedAt)
    SELECT t.TaskId, e.UserId, m.UserId, @Now FROM @Tasks t
    JOIN @Managers m ON m.Code = t.ManagerCode JOIN @Employees e ON e.ManagerCode = m.Code;
    UPDATE @Counts SET Inserted = @@ROWCOUNT WHERE TableName = N'TaskAssignments';

    INSERT dbo.Timesheets (EmployeeId, WorkDate, WeekStartDate, Status, SubmittedAt, ReviewedAt, ApprovedBy)
    SELECT EmployeeId, WorkDate, WeekStart, Status, SubmittedAt, ReviewedAt, ApprovedBy FROM @Days;
    UPDATE @Counts SET Inserted = @@ROWCOUNT WHERE TableName = N'Timesheets';

    INSERT dbo.TimesheetEntry (TimesheetId, TaskId, Minutes)
    SELECT s.Id, t.TaskId, 240 FROM dbo.Timesheets s
    JOIN @Employees e ON e.UserId = s.EmployeeId JOIN @Tasks t ON t.ManagerCode = e.ManagerCode;
    UPDATE @Counts SET Inserted = @@ROWCOUNT WHERE TableName = N'TimesheetEntry';

    IF (SELECT COUNT(*) FROM dbo.Projects) <> 2
       OR (SELECT COUNT(*) FROM dbo.ProjectManagerAssignments) <> 2
       OR (SELECT COUNT(*) FROM dbo.AvailableTasks) <> 4
       OR (SELECT COUNT(*) FROM dbo.TaskAssignments) <> 14
       OR (SELECT COUNT(*) FROM dbo.Timesheets) <> 133
       OR (SELECT COUNT(*) FROM dbo.TimesheetEntry) <> 266
       OR (SELECT SUM(Minutes) FROM dbo.TimesheetEntry) <> 63840
        THROW 50006, 'Unexpected Timesheet row counts or total minutes.', 1;

    IF EXISTS (
        SELECT 1 FROM @Managers m
        WHERE NOT EXISTS (
            SELECT 1 FROM dbo.Projects p JOIN dbo.ProjectManagerAssignments a ON a.ProjectId = p.Id
            WHERE p.Id = m.ProjectId AND p.Name = m.ProjectName AND p.Description = m.Description
              AND p.TotalHours = 1000 AND p.IsActive = 1 AND p.StartDate = '20261108' AND p.EndDate = '20261231'
              AND p.CreatedBy = m.UserId AND a.ManagerId = m.UserId AND a.AssignedBy = m.UserId
        )
    ) OR EXISTS (
        SELECT 1 FROM @Tasks t JOIN @Managers m ON m.Code = t.ManagerCode
        WHERE NOT EXISTS (
            SELECT 1 FROM dbo.AvailableTasks a
            WHERE a.Id = t.TaskId AND a.Name = t.Name AND a.ProjectId = m.ProjectId AND a.CreatedByManagerId = m.UserId
              AND a.IsActive = 1 AND a.StartDate = '20261108' AND a.EndDate = '20261231'
        )
    ) OR EXISTS (
        SELECT 1 FROM @Employees e JOIN @Managers m ON m.Code = e.ManagerCode JOIN @Tasks t ON t.ManagerCode = m.Code
        WHERE NOT EXISTS (
            SELECT 1 FROM dbo.TaskAssignments a WHERE a.EmployeeId = e.UserId AND a.TaskId = t.TaskId AND a.AssignedBy = m.UserId
        )
    )
        THROW 50007, 'Project, task, or assignment verification failed.', 1;

    IF EXISTS (
        SELECT EmployeeId, WorkDate, WeekStart, Status, SubmittedAt, ReviewedAt, ApprovedBy FROM @Days
        EXCEPT
        SELECT EmployeeId, WorkDate, WeekStartDate, Status, SubmittedAt, ReviewedAt, ApprovedBy FROM dbo.Timesheets
    ) OR EXISTS (
        SELECT 1 FROM dbo.Timesheets s JOIN @Employees e ON e.UserId = s.EmployeeId
        JOIN @Tasks t ON t.ManagerCode = e.ManagerCode
        WHERE NOT EXISTS (
            SELECT 1 FROM dbo.TimesheetEntry x WHERE x.TimesheetId = s.Id AND x.TaskId = t.TaskId AND x.Minutes = 240
        )
    ) OR EXISTS (SELECT 1 FROM dbo.Timesheets WHERE WorkDate > @Today)
        THROW 50008, 'Work dates, approval metadata, or daily task minutes failed verification.', 1;

    DECLARE @Summary table (ManagerName nvarchar(200), EmployeeName nvarchar(200), WeekStart date,
                            Status nvarchar(10), WorkingDays int, Hours int);
    INSERT @Summary
    SELECT m.FullName, e.FullName, s.WeekStartDate, s.Status, COUNT(DISTINCT s.Id), SUM(x.Minutes) / 60
    FROM dbo.Timesheets s JOIN dbo.TimesheetEntry x ON x.TimesheetId = s.Id
    JOIN @Employees e ON e.UserId = s.EmployeeId JOIN @Managers m ON m.Code = e.ManagerCode
    GROUP BY m.FullName, e.FullName, s.WeekStartDate, s.Status;

    IF (SELECT COUNT(*) FROM @Summary) <> 28 OR EXISTS (
        SELECT 1 FROM @Summary s JOIN @Weeks w ON w.WeekStart = s.WeekStart
        WHERE s.WorkingDays <> w.Workdays OR s.Hours <> w.Workdays * 8 OR s.Status <> w.Status
    )
        THROW 50009, 'Weekly Timesheet totals failed verification.', 1;

    IF @UsersBefore <> HASHBYTES('SHA2_256',
        (SELECT * FROM dbo.Users ORDER BY Id FOR JSON PATH, INCLUDE_NULL_VALUES))
        THROW 50010, 'Existing user records changed during the reset.', 1;

    COMMIT TRANSACTION;

    SELECT TableName, Deleted, Inserted FROM @Counts ORDER BY SortOrder;
    SELECT ManagerName, EmployeeName, WeekStart, Status, WorkingDays, Hours
    FROM @Summary ORDER BY ManagerName, EmployeeName, WeekStart;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
