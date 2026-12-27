-- 20,000 open jobs spread over 500 companies, each with one active employer.
SET NOCOUNT ON;
SELECT TOP (500) NEWID() AS TenantId, ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS N
INTO #Companies FROM sys.all_objects;

INSERT INTO Tenants (Id, Name, Slug, IsActive, CreatedAt, UpdatedAt)
SELECT TenantId, CONCAT('Load Company ', N), CONCAT('load-', TenantId), 1, SYSUTCDATETIME(), SYSUTCDATETIME() FROM #Companies;

-- The password value is not a valid hash, so nobody can sign in to these accounts.
INSERT INTO Users (Id, TenantId, Email, PasswordHash, FirstName, LastName, Role, IsActive, SecurityVersion, CreatedAt, UpdatedAt)
SELECT NEWID(), TenantId, CONCAT(TenantId, '@load.test'), 'disabled', 'Load', 'Employer', 2, 1, NEWID(), SYSUTCDATETIME(), SYSUTCDATETIME() FROM #Companies;

WITH Numbers AS (
    SELECT TOP (20000) ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS N
    FROM sys.all_objects AS a CROSS JOIN sys.all_objects AS b
)
INSERT INTO Jobs (Id, TenantId, Title, Description, Location, SalaryMin, SalaryMax, JobType, IsActive, CreatedAt, UpdatedAt)
SELECT NEWID(), c.TenantId,
       CONCAT(CHOOSE(n.N % 8 + 1, 'Engineer', 'Analyst', 'Designer', 'Manager', 'Developer', 'Nurse', 'Accountant', 'Teacher'), ' ', n.N),
       REPLICATE(N'Load test description. ', 40),
       CHOOSE(n.N / 8 % 4 + 1, 'Dubai', 'Riyadh', 'Kochi', 'Remote'),
       1000, 2000, n.N % 5 + 1, 1,
       DATEADD(SECOND, -n.N, SYSUTCDATETIME()), SYSUTCDATETIME()
FROM Numbers AS n JOIN #Companies AS c ON c.N = n.N % 500 + 1;

SELECT COUNT(*) AS SeededJobs FROM Jobs;
