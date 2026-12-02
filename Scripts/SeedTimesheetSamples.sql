-- Run against the migrated local Timesheet development database.
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET TRANSACTION ISOLATION LEVEL SERIALIZABLE;

IF DB_NAME() <> N'e_servicesDB'
    THROW 50000, 'This script targets e_servicesDB.', 1;

BEGIN TRANSACTION;

DECLARE @Now datetime2 = SYSUTCDATETIME();
DECLARE @Today date = CAST(@Now AT TIME ZONE 'UTC' AT TIME ZONE 'Jordan Standard Time' AS date);
DECLARE @StartDate date = DATEADD(day, -7, @Today);
DECLARE @EndDate date = DATEADD(day, 30, @Today);
DECLARE @Samples table (EmployeeCode nvarchar(50), ProjectName nvarchar(200), ManagerId int, ProjectId int);

INSERT @Samples (EmployeeCode, ProjectName, ManagerId)
SELECT sample.EmployeeCode, sample.ProjectName, u.Id
FROM (VALUES
    (N'EMP003', N'Timesheet Sample - Engineering (EMP003)'),
    (N'EMP004', N'Timesheet Sample - Marketing (EMP004)')
) sample(EmployeeCode, ProjectName)
LEFT JOIN dbo.Users u ON u.EmployeeCode = sample.EmployeeCode AND u.IsActive = 1;

IF EXISTS (
    SELECT 1 FROM @Samples s
    WHERE s.ManagerId IS NULL OR NOT EXISTS (
        SELECT 1 FROM dbo.Users e
        WHERE e.ManagerCode = s.EmployeeCode AND e.IsActive = 1 AND e.Id <> s.ManagerId
    )
)
    THROW 50001, 'Both sample managers must exist, be active and have active direct reports.', 1;

INSERT dbo.Projects (Name, Description, TotalHours, StartDate, EndDate, CreatedBy, CreatedAt, IsActive)
SELECT s.ProjectName, N'Timesheet workflow sample', 120, @StartDate, @EndDate, s.ManagerId, @Now, 1
FROM @Samples s
WHERE NOT EXISTS (
    SELECT 1 FROM dbo.Projects p WHERE p.Name = s.ProjectName AND p.CreatedBy = s.ManagerId
);

UPDATE s SET ProjectId = p.Id
FROM @Samples s
JOIN dbo.Projects p ON p.Name = s.ProjectName AND p.CreatedBy = s.ManagerId;

UPDATE p SET StartDate = @StartDate, EndDate = @EndDate, IsActive = 1
FROM dbo.Projects p JOIN @Samples s ON s.ProjectId = p.Id;

INSERT dbo.ProjectManagerAssignments (ProjectId, ManagerId, AssignedBy, AssignedAt)
SELECT s.ProjectId, s.ManagerId, s.ManagerId, @Now
FROM @Samples s
WHERE NOT EXISTS (
    SELECT 1 FROM dbo.ProjectManagerAssignments a WHERE a.ProjectId = s.ProjectId AND a.ManagerId = s.ManagerId
);

DECLARE @Tasks table (Name nvarchar(200) PRIMARY KEY);
INSERT @Tasks VALUES (N'Timesheet Sample - Planning'), (N'Timesheet Sample - Delivery'), (N'Timesheet Sample - Review');

INSERT dbo.AvailableTasks (Name, Description, StartDate, EndDate, IsActive, CreatedByManagerId, ProjectId)
SELECT n.Name, N'Timesheet workflow sample', @StartDate, @EndDate, 1, s.ManagerId, s.ProjectId
FROM @Samples s CROSS JOIN @Tasks n
WHERE NOT EXISTS (
    SELECT 1 FROM dbo.AvailableTasks t
    WHERE t.ProjectId = s.ProjectId AND t.CreatedByManagerId = s.ManagerId AND t.Name = n.Name
);

UPDATE t SET StartDate = @StartDate, EndDate = @EndDate, IsActive = 1
FROM dbo.AvailableTasks t
JOIN @Samples s ON s.ProjectId = t.ProjectId AND s.ManagerId = t.CreatedByManagerId
JOIN @Tasks n ON n.Name = t.Name;

INSERT dbo.TaskAssignments (TaskId, EmployeeId, AssignedBy, AssignedAt)
SELECT t.Id, e.Id, s.ManagerId, @Now
FROM @Samples s
JOIN dbo.AvailableTasks t ON t.ProjectId = s.ProjectId AND t.CreatedByManagerId = s.ManagerId
JOIN @Tasks n ON n.Name = t.Name
JOIN dbo.Users e ON e.ManagerCode = s.EmployeeCode AND e.IsActive = 1 AND e.Id <> s.ManagerId
WHERE NOT EXISTS (
    SELECT 1 FROM dbo.TaskAssignments a WHERE a.TaskId = t.Id AND a.EmployeeId = e.Id
);

COMMIT TRANSACTION;

SELECT s.EmployeeCode AS ManagerCode, s.ProjectId, t.Id AS TaskId, t.Name AS TaskName,
       e.EmployeeCode, e.Id AS EmployeeId
FROM @Samples s
JOIN dbo.AvailableTasks t ON t.ProjectId = s.ProjectId AND t.CreatedByManagerId = s.ManagerId
JOIN @Tasks n ON n.Name = t.Name
JOIN dbo.TaskAssignments a ON a.TaskId = t.Id
JOIN dbo.Users e ON e.Id = a.EmployeeId AND e.ManagerCode = s.EmployeeCode AND e.IsActive = 1
ORDER BY s.EmployeeCode, t.Id, e.EmployeeCode;
