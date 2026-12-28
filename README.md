# SQL2000 Recovery Assistant

**Version 3.0.0** · C# 2.0 · .NET Framework 2.0 · SQL Server 2000

A safe-first operator console for legacy SQL Server 2000 database diagnostics, maintenance and guided recovery.

## Version 3.0

- Redesigned operator console: centered product header, connection dashboard, grouped menus, consistent prompts and color-coded status feedback.
- Server/database inventory with state, access mode, file count and estimated database size.
- SQL Server ERRORLOG inspection using the legacy error-log reader.
- Heuristic recovery-log analyzer for common SQL I/O and consistency signatures (823/824/825, 8951/8955, 644 and allocation-error mentions).
- Recovery decision guide based on database state and the legacy SUSPECT status bit.
- Database file inventory with logical names, physical paths, file IDs and sizes.
- Read-only DBCC SHOWCONTIG index-layout inspection.
- Read-only orphaned database-user report (sp_change_users_login Report mode).
- HTML health report and CSV inventory export.
- Destructive REPAIR_ALLOW_DATA_LOSS and REPAIR_REBUILD flows now require a clean, explicit post-repair CHECKDB summary before MULTI_USER can be restored. If verification is missing, inconclusive or reports errors, SINGLE_USER is retained.
- SQL Server 2000-compatible catalogs and syntax; .NET Framework 2.0 target retained.
- Backup-media verification using RESTORE VERIFYONLY (does not replace a test restore).
- Explicit, guarded orphaned-user remapping to an already-existing SQL login; no login creation or password reset.
- Database compatibility-level inventory from master..sysdatabases.\n- Extended administration toolkit: object-level CHECKTABLE/CHECKFILEGROUP, index-maintenance preview generation, backup history/LSN overview, restore-plan template, active-session/blocking snapshot, SQL Agent job status, transaction-log usage and database/file growth inventory.
- Recovery preflight: database state/access, MDF/NDF/LDF paths, SQL Server-host file visibility through xp_fileexist, drive free-space inventory through xp_fixeddrives, and allocated database size.
- Read-only CHECKDB intelligence: message-level triage for I/O, allocation, consistency, index/key and metadata signatures, explicit summary detection, elapsed time and conservative next-step guidance.
- Sequenced timestamped audit trail (`Audit_*.log`) alongside the detailed operation log; all existing logged actions, operator confirmations, DBCC messages, errors and verification outcomes are recorded.

## Main menu

1. Refresh database status and file inventory.
2. Create a full database backup (requires ONLINE).
3. Run read-only DBCC CHECKDB.
4. Run last-resort REPAIR_ALLOW_DATA_LOSS (destructive).
5. Export SQL Server 2000 maintenance scripts.
6. Interactive database maintenance.
7. SUSPECT database diagnosis and guided recovery.
8. Diagnostics, ERRORLOG and health reports.
9. Recovery preflight (database state, file visibility and drive space).
10. Read-only CHECKDB intelligence / corruption classification.\n11. Extended administration and monitoring.

## Diagnostics menu

- Server and database health overview.
- Active SQL Server ERRORLOG scan.
- Orphaned database-user report (Report mode only).
- HTML health report.
- Physical database file inventory.
- SQL Server 2000 recovery decision guide.
- Read-only DBCC SHOWCONTIG index inspection.
- CSV database inventory.
- Heuristic analysis of the latest application recovery log.
- RESTORE VERIFYONLY for an existing backup file on the SQL Server host.
- Explicit orphaned-user-to-existing-login mapping after principal checks and exact typed confirmation.
- Compatibility-level inventory.

The ERRORLOG, recovery-log and CHECKDB analyzers are aids for triage. They do not replace a complete DBCC CHECKDB review and cannot prove that a database is healthy.

## SUSPECT recovery and repair safety

SQL Server 2000 does not provide the later EMERGENCY database state. This tool does not edit master..sysdatabases status bits, blindly clear SUSPECT, restart SQL Server, rename/delete database files, or run undocumented DBCC REBUILD_LOG.

The guided SUSPECT repair path:
1. Requires the operator to confirm that offline copies of every MDF/NDF/LDF file have been made while the SQL Server service is stopped.
2. Requests SINGLE_USER access.
3. Runs DBCC CHECKDB with REPAIR_ALLOW_DATA_LOSS.
4. Runs a separate read-only CHECKDB.
5. Restores MULTI_USER only when the verification summary is explicitly detected as zero allocation errors and zero consistency errors, and the database is ONLINE. Missing, unrecognized or non-zero verification output leaves the database in SINGLE_USER for manual investigation.

The ordinary REPAIR_ALLOW_DATA_LOSS and REPAIR_REBUILD menu paths apply the same fail-closed verification principle.

This is not a universal SUSPECT recovery procedure. A failed log redo, missing/corrupt log, storage failure or metadata corruption may require a different recovery path. The application does not automatically rebuild a transaction log or copy database files.

## Maintenance menu

The interactive maintenance menu intentionally excludes:
- Bulk conversion of matching columns to NVARCHAR(255).
- Global trimming of VARCHAR columns.
- SATNA deletion of invalid behrtgsmsg rows.

The menu includes replication conflict-table discovery, replication cleanup, REPAIR_REBUILD, old SQL Agent job cleanup and registered server-name maintenance. Review each destructive action carefully and run it only in an approved maintenance window.

## Safety checklist

Before any destructive operation:

- Stop SQL Server and make offline copies of all MDF, NDF and LDF files to separate storage.
- Preserve SQL Server ERRORLOG and relevant Windows System event logs.
- Resolve disk, controller and I/O errors before database repair.
- Ensure no other application or administrator is occupying the SINGLE_USER connection.
- Use a maintenance window and verify backups.
- After repair, validate application-level data and relationships and take a new full backup.

Preflight file visibility and free-space checks run from the SQL Server host; they do not prove that files are readable, storage is healthy, or backups are restorable. Drive free space is reported as an observation, not treated as a universal repair-space guarantee.

CHECKDB classification is heuristic and message-based. It groups output for operator review; it does not infer a safe repair mode, automatically rebuild indexes, or launch REPAIR_ALLOW_DATA_LOSS. I/O signals take priority: fix storage problems before database repair.

The sequenced audit trail is written beside the executable. Preserve both `Recovery_*.log` and `Audit_*.log` with the database file copies and ERRORLOG when escalating a recovery incident. These local logs may contain database names, paths and SQL error details; protect them as operational records.

A successful CHECKDB does not prove application-level business data is correct. The tool intentionally leaves SINGLE_USER in place when verification is uncertain; an administrator must then investigate and decide how to proceed.

## Build and run

Open SQL2000-Recovery-Assistant.csproj in Visual Studio 2008 or build with an MSBuild/.NET Framework 2.0 reference-assembly toolchain.

The GitHub Actions workflow builds on Windows, derives the release version from AssemblyFileVersion, and packages versioned executable and ZIP files (for example, SQL2000-Recovery-Assistant-v3.0.0.exe). Releases are published from main when the release marker is present.

Launch the executable and enter the SQL Server host, SQL login, password and database name. Backup paths are interpreted by the SQL Server host, not necessarily the workstation running this utility. Most diagnostic, backup and repair actions require sysadmin-level permissions.

## Compatibility

- C# 2.0 language syntax
- .NET Framework 2.0
- System.Data.SqlClient
- SQL Server 2000 catalogs and DBCC syntax

Use at your own risk. Test against a copy before touching production databases.
