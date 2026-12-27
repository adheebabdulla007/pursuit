SET NOCOUNT ON;
SELECT DATABASEPROPERTYEX(DB_NAME(),'Collation') AS collation, COMPATIBILITY_LEVEL FROM sys.databases WHERE name=DB_NAME();
GO
CREATE TABLE #r(v varchar(20), cpu int, ms int, reads bigint);
DECLARE @k nvarchar(300)=N'%Engineer 5123%', @ku nvarchar(300)=N'%ENGINEER 5123%', @i int=0, @c int, @c0 int, @t datetime2, @l0 bigint, @id uniqueidentifier, @s nvarchar(max);
WHILE @i<20 BEGIN
 SELECT @c0=cpu_time,@l0=logical_reads,@t=SYSUTCDATETIME() FROM sys.dm_exec_requests WHERE session_id=@@SPID;
 SELECT TOP 10 @id=j.Id FROM Jobs j WHERE j.IsActive=1 AND EXISTS(SELECT 1 FROM Tenants t WHERE t.IsActive=1 AND EXISTS(SELECT 1 FROM Users u WHERE u.TenantId=t.Id AND u.IsActive=1 AND u.Role=2) AND t.Id=j.TenantId) AND j.Title LIKE @k ESCAPE N'\' ORDER BY j.CreatedAt DESC,j.Id DESC;
 INSERT #r SELECT 'current',cpu_time-@c0,DATEDIFF(ms,@t,SYSUTCDATETIME()),logical_reads-@l0 FROM sys.dm_exec_requests WHERE session_id=@@SPID;
 SELECT @c0=cpu_time,@l0=logical_reads,@t=SYSUTCDATETIME() FROM sys.dm_exec_requests WHERE session_id=@@SPID;
 SELECT TOP 10 @id=j.Id FROM Jobs j WHERE j.IsActive=1 AND EXISTS(SELECT 1 FROM Tenants t WHERE t.IsActive=1 AND EXISTS(SELECT 1 FROM Users u WHERE u.TenantId=t.Id AND u.IsActive=1 AND u.Role=2) AND t.Id=j.TenantId) AND UPPER(j.Title) COLLATE Latin1_General_100_BIN2 LIKE @ku ESCAPE N'\' ORDER BY j.CreatedAt DESC,j.Id DESC;
 INSERT #r SELECT 'upper-bin2',cpu_time-@c0,DATEDIFF(ms,@t,SYSUTCDATETIME()),logical_reads-@l0 FROM sys.dm_exec_requests WHERE session_id=@@SPID;
 SELECT @c0=cpu_time,@l0=logical_reads,@t=SYSUTCDATETIME() FROM sys.dm_exec_requests WHERE session_id=@@SPID;
 SELECT TOP 10 @id=j.Id FROM Jobs j WHERE j.IsActive=1 AND EXISTS(SELECT 1 FROM Tenants t WHERE t.IsActive=1 AND EXISTS(SELECT 1 FROM Users u WHERE u.TenantId=t.Id AND u.IsActive=1 AND u.Role=2) AND t.Id=j.TenantId) ORDER BY j.CreatedAt DESC,j.Id DESC;
 INSERT #r SELECT 'no-text',cpu_time-@c0,DATEDIFF(ms,@t,SYSUTCDATETIME()),logical_reads-@l0 FROM sys.dm_exec_requests WHERE session_id=@@SPID;
 SELECT @c0=cpu_time,@l0=logical_reads,@t=SYSUTCDATETIME() FROM sys.dm_exec_requests WHERE session_id=@@SPID;
 SELECT @c=COUNT(*) FROM Jobs j WHERE j.IsActive=1 AND j.Title LIKE @k ESCAPE N'\';
 INSERT #r SELECT 'like-only',cpu_time-@c0,DATEDIFF(ms,@t,SYSUTCDATETIME()),logical_reads-@l0 FROM sys.dm_exec_requests WHERE session_id=@@SPID;
 SET @i+=1;
END
SELECT v,AVG(cpu) avg_cpu,AVG(ms) avg_ms,MAX(ms) max_ms,AVG(reads) avg_reads FROM #r GROUP BY v;
GO
