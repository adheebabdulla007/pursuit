SET NOCOUNT ON;
CREATE TABLE #r(phase varchar(10), v varchar(20), cpu int, ms int, reads bigint);
GO

DECLARE @k nvarchar(300)=N'%Engineer 5128%', @i int=0, @c int, @c0 int, @t datetime2, @l0 bigint, @id uniqueidentifier, @s nvarchar(max), @b1 uniqueidentifier=NEWID(), @b2 uniqueidentifier=NEWID();
WHILE @i<15 BEGIN
 SELECT @c0=cpu_time,@l0=logical_reads,@t=SYSUTCDATETIME() FROM sys.dm_exec_requests WHERE session_id=@@SPID;
 SELECT TOP 10 @id=j.Id,@s=j.Description FROM Jobs j WHERE j.IsActive=1 AND EXISTS(SELECT 1 FROM Tenants t WHERE t.IsActive=1 AND EXISTS(SELECT 1 FROM Users u WHERE u.TenantId=t.Id AND u.IsActive=1 AND u.Role=2) AND t.Id=j.TenantId) AND j.Title LIKE @k ESCAPE N'\' ORDER BY j.CreatedAt DESC,j.Id DESC;
 INSERT #r SELECT 'auto','current',cpu_time-@c0,DATEDIFF(ms,@t,SYSUTCDATETIME()),logical_reads-@l0 FROM sys.dm_exec_requests WHERE session_id=@@SPID;
 SELECT @c0=cpu_time,@l0=logical_reads,@t=SYSUTCDATETIME() FROM sys.dm_exec_requests WHERE session_id=@@SPID;
 SELECT TOP 10 @id=j.Id,@s=j.Description FROM Jobs j WHERE j.IsActive=1 AND EXISTS(SELECT 1 FROM Tenants t WHERE t.IsActive=1 AND EXISTS(SELECT 1 FROM Users u WHERE u.TenantId=t.Id AND u.IsActive=1 AND u.Role=2) AND t.Id=j.TenantId) ORDER BY j.CreatedAt DESC,j.Id DESC;
 INSERT #r SELECT 'auto','current-notext',cpu_time-@c0,DATEDIFF(ms,@t,SYSUTCDATETIME()),logical_reads-@l0 FROM sys.dm_exec_requests WHERE session_id=@@SPID;
 SELECT @c0=cpu_time,@l0=logical_reads,@t=SYSUTCDATETIME() FROM sys.dm_exec_requests WHERE session_id=@@SPID;
 SELECT TOP 10 @id=j.Id,@s=j.Description FROM Jobs j JOIN Tenants t ON t.Id=j.TenantId WHERE j.IsActive=1 AND t.IsActive=1 AND EXISTS(SELECT 1 FROM Users u WHERE u.TenantId=t.Id AND u.IsActive=1 AND u.Role=2) AND j.Title LIKE @k ESCAPE N'\' ORDER BY j.CreatedAt DESC,j.Id DESC;
 INSERT #r SELECT 'auto','join-form',cpu_time-@c0,DATEDIFF(ms,@t,SYSUTCDATETIME()),logical_reads-@l0 FROM sys.dm_exec_requests WHERE session_id=@@SPID;
 SELECT @c0=cpu_time,@l0=logical_reads,@t=SYSUTCDATETIME() FROM sys.dm_exec_requests WHERE session_id=@@SPID;
 SELECT TOP 10 @id=j.Id,@s=j.Description FROM Jobs j JOIN Tenants t ON t.Id=j.TenantId WHERE j.IsActive=1 AND t.IsActive=1 AND j.Title LIKE @k ESCAPE N'\' ORDER BY j.CreatedAt DESC,j.Id DESC;
 INSERT #r SELECT 'auto','tenant-flag',cpu_time-@c0,DATEDIFF(ms,@t,SYSUTCDATETIME()),logical_reads-@l0 FROM sys.dm_exec_requests WHERE session_id=@@SPID;
 SELECT @c0=cpu_time,@l0=logical_reads,@t=SYSUTCDATETIME() FROM sys.dm_exec_requests WHERE session_id=@@SPID;
 SELECT TOP 10 @id=j.Id,@s=j.Description FROM Jobs j JOIN Tenants t ON t.Id=j.TenantId WHERE j.IsActive=1 AND j.TenantId NOT IN (@b1,@b2) AND j.Title LIKE @k ESCAPE N'\' ORDER BY j.CreatedAt DESC,j.Id DESC;
 INSERT #r SELECT 'auto','blocked-list',cpu_time-@c0,DATEDIFF(ms,@t,SYSUTCDATETIME()),logical_reads-@l0 FROM sys.dm_exec_requests WHERE session_id=@@SPID;
 SELECT @c0=cpu_time,@l0=logical_reads,@t=SYSUTCDATETIME() FROM sys.dm_exec_requests WHERE session_id=@@SPID;
 SELECT @id=t.Id FROM Tenants t WHERE t.IsActive=0 OR NOT EXISTS(SELECT 1 FROM Users u WHERE u.TenantId=t.Id AND u.IsActive=1 AND u.Role=2);
 INSERT #r SELECT 'auto','blocked-lookup',cpu_time-@c0,DATEDIFF(ms,@t,SYSUTCDATETIME()),logical_reads-@l0 FROM sys.dm_exec_requests WHERE session_id=@@SPID;
 SELECT @c0=cpu_time,@l0=logical_reads,@t=SYSUTCDATETIME() FROM sys.dm_exec_requests WHERE session_id=@@SPID;
 SELECT @c=COUNT(*) FROM Jobs j WHERE j.IsActive=1 AND j.Title LIKE @k ESCAPE N'\';
 INSERT #r SELECT 'auto','like-only',cpu_time-@c0,DATEDIFF(ms,@t,SYSUTCDATETIME()),logical_reads-@l0 FROM sys.dm_exec_requests WHERE session_id=@@SPID;
 SET @i+=1;
END
GO
UPDATE STATISTICS Jobs WITH FULLSCAN; UPDATE STATISTICS Users WITH FULLSCAN; UPDATE STATISTICS Tenants WITH FULLSCAN;
DECLARE @k nvarchar(300)=N'%Engineer 5128%', @i int=0, @c int, @c0 int, @t datetime2, @l0 bigint, @id uniqueidentifier, @s nvarchar(max), @b1 uniqueidentifier=NEWID(), @b2 uniqueidentifier=NEWID();
WHILE @i<15 BEGIN
 SELECT @c0=cpu_time,@l0=logical_reads,@t=SYSUTCDATETIME() FROM sys.dm_exec_requests WHERE session_id=@@SPID;
 SELECT TOP 10 @id=j.Id,@s=j.Description FROM Jobs j WHERE j.IsActive=1 AND EXISTS(SELECT 1 FROM Tenants t WHERE t.IsActive=1 AND EXISTS(SELECT 1 FROM Users u WHERE u.TenantId=t.Id AND u.IsActive=1 AND u.Role=2) AND t.Id=j.TenantId) AND j.Title LIKE @k ESCAPE N'\' ORDER BY j.CreatedAt DESC,j.Id DESC;
 INSERT #r SELECT 'fullstats','current',cpu_time-@c0,DATEDIFF(ms,@t,SYSUTCDATETIME()),logical_reads-@l0 FROM sys.dm_exec_requests WHERE session_id=@@SPID;
 SELECT @c0=cpu_time,@l0=logical_reads,@t=SYSUTCDATETIME() FROM sys.dm_exec_requests WHERE session_id=@@SPID;
 SELECT TOP 10 @id=j.Id,@s=j.Description FROM Jobs j WHERE j.IsActive=1 AND EXISTS(SELECT 1 FROM Tenants t WHERE t.IsActive=1 AND EXISTS(SELECT 1 FROM Users u WHERE u.TenantId=t.Id AND u.IsActive=1 AND u.Role=2) AND t.Id=j.TenantId) ORDER BY j.CreatedAt DESC,j.Id DESC;
 INSERT #r SELECT 'fullstats','current-notext',cpu_time-@c0,DATEDIFF(ms,@t,SYSUTCDATETIME()),logical_reads-@l0 FROM sys.dm_exec_requests WHERE session_id=@@SPID;
 SELECT @c0=cpu_time,@l0=logical_reads,@t=SYSUTCDATETIME() FROM sys.dm_exec_requests WHERE session_id=@@SPID;
 SELECT TOP 10 @id=j.Id,@s=j.Description FROM Jobs j JOIN Tenants t ON t.Id=j.TenantId WHERE j.IsActive=1 AND t.IsActive=1 AND EXISTS(SELECT 1 FROM Users u WHERE u.TenantId=t.Id AND u.IsActive=1 AND u.Role=2) AND j.Title LIKE @k ESCAPE N'\' ORDER BY j.CreatedAt DESC,j.Id DESC;
 INSERT #r SELECT 'fullstats','join-form',cpu_time-@c0,DATEDIFF(ms,@t,SYSUTCDATETIME()),logical_reads-@l0 FROM sys.dm_exec_requests WHERE session_id=@@SPID;
 SELECT @c0=cpu_time,@l0=logical_reads,@t=SYSUTCDATETIME() FROM sys.dm_exec_requests WHERE session_id=@@SPID;
 SELECT TOP 10 @id=j.Id,@s=j.Description FROM Jobs j JOIN Tenants t ON t.Id=j.TenantId WHERE j.IsActive=1 AND t.IsActive=1 AND j.Title LIKE @k ESCAPE N'\' ORDER BY j.CreatedAt DESC,j.Id DESC;
 INSERT #r SELECT 'fullstats','tenant-flag',cpu_time-@c0,DATEDIFF(ms,@t,SYSUTCDATETIME()),logical_reads-@l0 FROM sys.dm_exec_requests WHERE session_id=@@SPID;
 SELECT @c0=cpu_time,@l0=logical_reads,@t=SYSUTCDATETIME() FROM sys.dm_exec_requests WHERE session_id=@@SPID;
 SELECT TOP 10 @id=j.Id,@s=j.Description FROM Jobs j JOIN Tenants t ON t.Id=j.TenantId WHERE j.IsActive=1 AND j.TenantId NOT IN (@b1,@b2) AND j.Title LIKE @k ESCAPE N'\' ORDER BY j.CreatedAt DESC,j.Id DESC;
 INSERT #r SELECT 'fullstats','blocked-list',cpu_time-@c0,DATEDIFF(ms,@t,SYSUTCDATETIME()),logical_reads-@l0 FROM sys.dm_exec_requests WHERE session_id=@@SPID;
 SELECT @c0=cpu_time,@l0=logical_reads,@t=SYSUTCDATETIME() FROM sys.dm_exec_requests WHERE session_id=@@SPID;
 SELECT @id=t.Id FROM Tenants t WHERE t.IsActive=0 OR NOT EXISTS(SELECT 1 FROM Users u WHERE u.TenantId=t.Id AND u.IsActive=1 AND u.Role=2);
 INSERT #r SELECT 'fullstats','blocked-lookup',cpu_time-@c0,DATEDIFF(ms,@t,SYSUTCDATETIME()),logical_reads-@l0 FROM sys.dm_exec_requests WHERE session_id=@@SPID;
 SELECT @c0=cpu_time,@l0=logical_reads,@t=SYSUTCDATETIME() FROM sys.dm_exec_requests WHERE session_id=@@SPID;
 SELECT @c=COUNT(*) FROM Jobs j WHERE j.IsActive=1 AND j.Title LIKE @k ESCAPE N'\';
 INSERT #r SELECT 'fullstats','like-only',cpu_time-@c0,DATEDIFF(ms,@t,SYSUTCDATETIME()),logical_reads-@l0 FROM sys.dm_exec_requests WHERE session_id=@@SPID;
 SET @i+=1;
END
GO
SELECT phase,v,AVG(cpu) avg_cpu,AVG(ms) avg_ms,MAX(ms) max_ms,AVG(reads) avg_reads FROM #r GROUP BY phase,v ORDER BY phase,v;
GO
SET SHOWPLAN_TEXT ON;
GO
DECLARE @k nvarchar(300)=N'%Engineer 5128%', @id uniqueidentifier, @s nvarchar(max);
SELECT TOP 10 @id=j.Id,@s=j.Description FROM Jobs j WHERE j.IsActive=1 AND EXISTS(SELECT 1 FROM Tenants t WHERE t.IsActive=1 AND EXISTS(SELECT 1 FROM Users u WHERE u.TenantId=t.Id AND u.IsActive=1 AND u.Role=2) AND t.Id=j.TenantId) AND j.Title LIKE @k ESCAPE N'\' ORDER BY j.CreatedAt DESC,j.Id DESC;
SELECT TOP 10 @id=j.Id,@s=j.Description FROM Jobs j WHERE j.IsActive=1 AND EXISTS(SELECT 1 FROM Tenants t WHERE t.IsActive=1 AND EXISTS(SELECT 1 FROM Users u WHERE u.TenantId=t.Id AND u.IsActive=1 AND u.Role=2) AND t.Id=j.TenantId) ORDER BY j.CreatedAt DESC,j.Id DESC;
GO
SET SHOWPLAN_TEXT OFF;
GO
