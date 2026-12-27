# SQL2000 Recovery Assistant

**Version 2.0.0** · C# 2.0 · .NET Framework 2.0 · SQL Server 2000

A legacy SQL Server diagnostic and maintenance console utility, designed for SQL Server 2000 environments and compatible with older Windows Server deployments.

## Version 2 highlights

- Guided SUSPECT database diagnosis and a separately confirmed REPAIR_ALLOW_DATA_LOSS workflow.
- Post-repair CHECKDB verification now fails closed: MULTI_USER is restored only when CHECKDB explicitly reports zero allocation and zero consistency errors and the database reports ONLINE.
- Legacy SQL Server 2000 catalog queries (master..sysdatabases, master..sysaltfiles) rather than modern catalog views.
- Interactive maintenance menu for replication cleanup, conflict-table handling, CHECKDB REPAIR_REBUILD, SQL Agent job cleanup and registered server-name maintenance.
- Timestamped operation logs, masked SQL password input and a console-oriented operator interface.
- Versioned executable metadata and repeatable Windows CI build/release packaging.

## Main menu

1. Refresh database status and file inventory.
2. Create a full database backup (requires ONLINE).
3. Run read-only DBCC CHECKDB (requires ONLINE).
4. Run REPAIR_ALLOW_DATA_LOSS after explicit confirmation (destructive).
5. Export the SQL Server 2000 maintenance script library.
6. Run interactive database maintenance actions.
7. Open SUSPECT database diagnosis and guided recovery.
0. Exit.

## SUSPECT recovery: important limitations

SQL Server 2000 does not provide the later EMERGENCY database state. This tool does not edit master..sysdatabases status bits, blindly clear SUSPECT, restart SQL Server, rename/delete database files, or run undocumented DBCC REBUILD_LOG.

The guided repair path:
1. Requires the operator to confirm that offline copies of every MDF/NDF/LDF file have been made while the SQL Server service is stopped.
2. Requests SINGLE_USER access.
3. Runs DBCC CHECKDB with REPAIR_ALLOW_DATA_LOSS.
4. Runs a separate read-only CHECKDB.
5. Restores MULTI_USER only when the verification summary is explicitly detected as zero allocation errors and zero consistency errors, and the database is ONLINE. Missing, unrecognized or non-zero verification output leaves the database in SINGLE_USER for manual investigation.

**This is a last-resort repair, not a universal SUSPECT recovery procedure.** A failed log redo, missing/corrupt log, storage failure or metadata corruption may require a different recovery path. It does not automatically rebuild a transaction log or create a backup of a SUSPECT database.

## Maintenance actions

The interactive maintenance menu intentionally excludes:
- Bulk conversion of matching columns to NVARCHAR(255).
- Global trimming of VARCHAR columns.
- SATNA deletion of invalid behrtgsmsg rows.

These actions were removed from the interactive maintenance menu and its associated script exports. Destructive maintenance should be tested on a disposable copy and performed only with a verified backup.

## Safety checklist

Before any destructive operation:

- Stop SQL Server and make offline copies of all MDF, NDF and LDF files to a separate storage location.
- Preserve the SQL Server ERRORLOG and relevant Windows/System event logs.
- Resolve disk, controller and I/O errors before database repair.
- Use a maintenance window and ensure no other application or administrator is connected.
- After repair, validate application-level data and relationships and take a new full backup.

A successful CHECKDB does not prove application-level business data is correct.

## Build

Open SQL2000-Recovery-Assistant.csproj in Visual Studio 2008 or build with an MSBuild/.NET Framework 2.0 reference-assembly toolchain.

Output: bin\\Release\\SQL2000-Recovery-Assistant.exe

GitHub Actions builds the application on Windows and packages the EXE with this README.

## Run

Launch the EXE and enter the SQL Server host, SQL login, password and database name. Backup paths are interpreted by the SQL Server service machine, not necessarily the workstation running this utility. Full diagnostics, backup and repair generally require a sysadmin-level SQL login.

## Compatibility

- C# 2.0 language syntax
- .NET Framework 2.0
- System.Data.SqlClient
- SQL Server 2000 system catalogs and command syntax

**Use at your own risk. Always test against a copy before touching production databases.**
