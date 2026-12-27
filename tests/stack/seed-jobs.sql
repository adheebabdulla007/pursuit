-- 20,000 open jobs owned by the most recently registered active employer.
SET NOCOUNT ON;
DECLARE @tenant uniqueidentifier =
    (SELECT TOP 1 TenantId FROM Users WHERE Role = 2 AND IsActive = 1 ORDER BY CreatedAt DESC);

WITH Numbers AS (
    SELECT TOP (20000) ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS N
    FROM sys.all_objects AS a CROSS JOIN sys.all_objects AS b
)
INSERT INTO Jobs (Id, TenantId, Title, Description, Location, SalaryMin, SalaryMax, JobType, IsActive, CreatedAt, UpdatedAt)
SELECT NEWID(), @tenant,
       CONCAT(CHOOSE(N % 8 + 1, 'Engineer', 'Analyst', 'Designer', 'Manager', 'Developer', 'Nurse', 'Accountant', 'Teacher'), ' ', N),
       REPLICATE(N'Load test description. ', 40),
       CHOOSE(N / 8 % 4 + 1, 'Dubai', 'Riyadh', 'Kochi', 'Remote'),
       1000, 2000, N % 5 + 1, 1,
       DATEADD(SECOND, -N, SYSUTCDATETIME()), SYSUTCDATETIME()
FROM Numbers;

SELECT COUNT(*) AS SeededJobs FROM Jobs;
