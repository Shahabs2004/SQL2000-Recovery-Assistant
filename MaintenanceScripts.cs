using System;
using System.IO;
using System.Text;

namespace SQL2000RecoveryAssistant
{
    internal sealed class MaintenanceScripts
    {
        public static string ExportAll(string baseDirectory)
        {
            string folder = Path.Combine(baseDirectory, "Maintenance-Scripts");
            Directory.CreateDirectory(folder);
            Write(folder, "01_Drop_Conflict_Tables.sql", ConflictTables);
            Write(folder, "02_Replication_Cleanup.sql", ReplicationCleanup);
            Write(folder, "03_CheckDB_Repair.sql", CheckDbRepair);
            Write(folder, "04_Rename_SQL_Server.sql", RenameServer);
            Write(folder, "05_Generate_Alter_Column.sql", AlterColumn);
            Write(folder, "06_Trim_All_Varchar_Columns.sql", TrimVarchar);
            Write(folder, "07_Remove_Old_Server_Agent_Jobs.sql", AgentJobs);
            Write(folder, "08_SATNA_Data_Cleanup.sql", SatnaCleanup);
            return folder;
        }

        private static void Write(string folder, string name, string content)
        {
            string path = Path.Combine(folder, name);
            using (StreamWriter writer = new StreamWriter(path, false, new UTF8Encoding(false)))
                writer.Write(content);
        }

        private const string ConflictTables = @"/*
 SQL Server 2000 - Drop replication conflict tables
 IMPORTANT: Run only during a maintenance window with no database activity.
 Review the preview first. @Execute defaults to 0 (preview only).
*/
USE [workflow]
GO
SET NOCOUNT ON
DECLARE @Execute bit
DECLARE @TableName varchar(255)
DECLARE @SQL varchar(8000)
SET @Execute = 0 -- Change to 1 only after reviewing the list.

SELECT name AS ConflictTable
FROM dbo.sysobjects
WHERE xtype = 'U' AND name LIKE '%onflict_%'
ORDER BY name

IF @Execute = 1
BEGIN
    DECLARE TableCursor CURSOR FOR
        SELECT name FROM dbo.sysobjects
        WHERE xtype = 'U' AND name LIKE '%onflict_%'
    OPEN TableCursor
    FETCH NEXT FROM TableCursor INTO @TableName
    WHILE @@FETCH_STATUS = 0
    BEGIN
        SET @SQL = 'DROP TABLE ' + QUOTENAME(@TableName)
        PRINT @SQL
        EXEC (@SQL)
        FETCH NEXT FROM TableCursor INTO @TableName
    END
    CLOSE TableCursor
    DEALLOCATE TableCursor
END
ELSE
    PRINT 'PREVIEW ONLY: set @Execute = 1 after review to drop these tables.'
GO
";

        private const string ReplicationCleanup = @"/*
 SQL Server 2000 - Replication cleanup guidance
 NEVER DELETE ROWS DIRECTLY FROM sysobjects or other system tables.
 Direct system-catalog DML is unsupported and can corrupt database metadata.
*/
USE [workflow]
GO
-- Inspect replication-related triggers and procedures first.
SELECT name, xtype
FROM dbo.sysobjects
WHERE xtype IN ('TR', 'P')
  AND (name LIKE 'ins[_]%' OR name LIKE 'del[_]%' OR name LIKE 'upd[_]%'
       OR name LIKE 'sp_cft%' OR name LIKE 'ctsv[_]%' OR name LIKE 'tsvw[_]%'
       OR name LIKE 'sel[_]%' OR name LIKE 'sp_ins[_]%' OR name LIKE 'sp_sel[_]%'
       OR name LIKE 'sp_upd[_]%')
ORDER BY xtype, name
GO
/*
If this database is intentionally being detached from replication, take a backup
and verify topology/ownership first. This supported procedure removes replication
configuration and related objects; it is NOT a cosmetic cleanup command.

Uncomment only when you deliberately want to remove replication from this database:
EXEC sp_removedbreplication 'workflow'
*/
";

        private const string CheckDbRepair = @"/*
 SQL Server 2000 - Database consistency checks and repair
 Start with the read-only check. Keep verified offline copies of MDF/NDF/LDF files.
*/
DBCC CHECKDB ('workflow') WITH ALL_ERRORMSGS
GO
-- Use only if CHECKDB reports repairable non-data-loss issues:
-- DBCC CHECKDB ('workflow', REPAIR_REBUILD) WITH ALL_ERRORMSGS
-- GO
/*
REPAIR_ALLOW_DATA_LOSS is a last resort and may delete rows/pages.
Use only after preserving original files and accepting data loss.
*/
-- EXEC sp_dboption 'workflow', 'single user', 'true'
-- GO
-- DBCC CHECKDB ('workflow', REPAIR_ALLOW_DATA_LOSS) WITH ALL_ERRORMSGS
-- GO
-- EXEC sp_dboption 'workflow', 'single user', 'false'
-- GO
";

        private const string RenameServer = @"/*
 SQL Server 2000 - Rename the local SQL Server registration
 Run from master. Replace both names. A SQL Server service restart is required.
Check SQL Agent jobs, replication, linked servers and client connection strings too.
*/
EXEC sp_helpserver
GO
SELECT @@SERVERNAME AS CurrentRegisteredServerName
GO
-- Replace old_name and new_name before running:
-- EXEC sp_dropserver 'old_name'
-- GO
-- EXEC sp_addserver 'new_name', 'local'
-- GO
";

        private const string AlterColumn = @"/*
 SQL Server 2000 - Generate ALTER COLUMN statements across tables.
 This script GENERATES statements only; it does not execute them.
 Review dependencies, indexes, constraints, data truncation and nullability first.
*/
USE [workflow]
GO
DECLARE @ColumnPattern varchar(128)
DECLARE @NewType varchar(100)
SET @ColumnPattern = '%RecordUser%'
SET @NewType = 'NVARCHAR(255)'

SELECT
    'ALTER TABLE ' + QUOTENAME(TABLE_SCHEMA) + '.' + QUOTENAME(TABLE_NAME) +
    ' ALTER COLUMN ' + QUOTENAME(COLUMN_NAME) + ' ' + @NewType +
    CASE WHEN IS_NULLABLE = 'YES' THEN ' NULL' ELSE ' NOT NULL' END AS GeneratedSQL
FROM INFORMATION_SCHEMA.COLUMNS
WHERE COLUMN_NAME LIKE @ColumnPattern
ORDER BY TABLE_SCHEMA, TABLE_NAME, ORDINAL_POSITION
GO
";

        private const string TrimVarchar = @"/*
 SQL Server 2000 - Trim leading/trailing spaces from every VARCHAR column.
 @Execute defaults to 0. Preview generated UPDATE statements before enabling.
 This can change application data; take a backup and schedule a maintenance window.
*/
USE [workflow]
GO
SET NOCOUNT ON
DECLARE @Execute bit
DECLARE @TableName sysname
DECLARE @ColumnName sysname
DECLARE @SQL varchar(8000)
SET @Execute = 0

DECLARE TrimCursor CURSOR FOR
SELECT TABLE_NAME, COLUMN_NAME
FROM INFORMATION_SCHEMA.COLUMNS
WHERE DATA_TYPE = 'varchar'
ORDER BY TABLE_NAME, ORDINAL_POSITION

OPEN TrimCursor
FETCH NEXT FROM TrimCursor INTO @TableName, @ColumnName
WHILE @@FETCH_STATUS = 0
BEGIN
    SET @SQL = 'UPDATE ' + QUOTENAME(@TableName) +
        ' SET ' + QUOTENAME(@ColumnName) + ' = LTRIM(RTRIM(' +
        QUOTENAME(@ColumnName) + ')) WHERE ' + QUOTENAME(@ColumnName) +
        ' <> LTRIM(RTRIM(' + QUOTENAME(@ColumnName) + '))'
    IF @Execute = 1
        EXEC (@SQL)
    ELSE
        PRINT @SQL
    FETCH NEXT FROM TrimCursor INTO @TableName, @ColumnName
END
CLOSE TrimCursor
DEALLOCATE TrimCursor
IF @Execute = 0 PRINT 'PREVIEW ONLY: set @Execute = 1 after reviewing the generated statements.'
GO
";

        private const string AgentJobs = @"/*
 SQL Server 2000 - Remove SQL Agent jobs owned by an old originating server.
 Preview first. Uses supported sp_delete_job instead of DELETE from msdb system tables.
*/
USE msdb
GO
DECLARE @OldServerName sysname
DECLARE @Execute bit
DECLARE @JobId binary(16)
SET @OldServerName = 'Old_Server_Name'
SET @Execute = 0 -- Change to 1 only after reviewing the jobs.

SELECT job_id, name, originating_server
FROM dbo.sysjobs
WHERE originating_server = @OldServerName

IF @Execute = 1
BEGIN
    DECLARE JobCursor CURSOR FOR
        SELECT job_id FROM dbo.sysjobs
        WHERE originating_server = @OldServerName
    OPEN JobCursor
    FETCH NEXT FROM JobCursor INTO @JobId
    WHILE @@FETCH_STATUS = 0
    BEGIN
        EXEC dbo.sp_delete_job @job_id = @JobId, @delete_unused_schedule = 1
        FETCH NEXT FROM JobCursor INTO @JobId
    END
    CLOSE JobCursor
    DEALLOCATE JobCursor
END
ELSE
    PRINT 'PREVIEW ONLY: set @Execute = 1 after reviewing the jobs.'
GO
";

        private const string SatnaCleanup = @"/*
 SATNA data cleanup - originally used for an NVARCHAR-to-numeric conversion issue.
 Verify the business rule and target database before enabling.
 Preview count first. @Execute defaults to 0 and transaction is rolled back.
*/
USE [workflow]
GO
DECLARE @Execute bit
SET @Execute = 0
SELECT COUNT(*) AS RowsMatching
FROM dbo.behrtgsmsg
WHERE LEN(sndaccnum) < 3 AND amountsgn = '+'

BEGIN TRANSACTION
IF @Execute = 1
BEGIN
    DELETE FROM dbo.behrtgsmsg
    WHERE LEN(sndaccnum) < 3 AND amountsgn = '+'
    SELECT @@ROWCOUNT AS RowsDeleted
    COMMIT TRANSACTION
END
ELSE
BEGIN
    PRINT 'PREVIEW ONLY: no rows deleted. Set @Execute = 1 to commit the deletion.'
    ROLLBACK TRANSACTION
END
GO
";
    }
}