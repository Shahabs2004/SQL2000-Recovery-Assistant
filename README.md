# SQL2000 Recovery Assistant

**Program by Shahab Sadeghi**

A C# console utility targeting **.NET Framework 2.0**, intended for SQL Server 2000 and Windows Server 2003.

## Current status: 0.1.0 - diagnostic foundation

This first version can:
- Connect using SQL Authentication (password input is masked and not logged).
- Display SQL Server version information.
- Inspect database status, access mode, and MDF/NDF/LDF paths.
- Detect the SQL Server 2000 SUSPECT status bit.
- For ONLINE databases, create a full backup, run read-only DBCC CHECKDB, and offer REPAIR_ALLOW_DATA_LOSS after explicit confirmations.
- Write a timestamped text log.

## Interactive repair actions

The main menu now includes **6. Interactive database fixes / maintenance**. This invokes
the SQL actions against the database selected at startup (except SQL Agent and server-name
operations, which act at the instance level). Available actions include conflict-table
removal, replication removal, CHECKDB REPAIR_REBUILD, bulk column alteration, VARCHAR
trimming, old SQL Agent job removal, the SATNA cleanup, and registered server renaming.

Each destructive action asks for a specific confirmation phrase. Bulk operations show
their targets before execution where practical. The application logs completed operations
and errors. These are real database changes, not just generated scripts.

**Important:** Run against a verified backup or a disposable copy first. Some actions
require exclusive access, a maintenance window, or a SQL Server service restart. The app
does not directly delete rows from SQL Server system catalogs. The REPAIR_ALLOW_DATA_LOSS
action remains separate because it can discard damaged data. A SUSPECT database may reject
many maintenance commands until its recovery state is addressed.

## Maintenance script library

Choose menu option **5** to export a set of SQL Server 2000 maintenance scripts into the
`Maintenance-Scripts` folder beside the EXE. The pack includes:

- Preview-first removal of replication conflict tables.
- Replication cleanup inspection and supported-procedure guidance.
- CHECKDB, REPAIR_REBUILD and separately commented REPAIR_ALLOW_DATA_LOSS examples.
- SQL Server registered-name change procedure.
- A generator for changing a similarly named column across tables.
- Preview-first trimming of VARCHAR columns.
- Preview-first SQL Agent job cleanup for an old originating server.
- The SATNA `behrtgsmsg` cleanup query, with preview/transaction safeguards.

The application exports these scripts; it does **not** execute them automatically. Review
each script, database name, and business impact before running it. Several operations are
destructive and require a maintenance window and a verified backup.

The supplied snippets that directly DELETE rows from `sysobjects`, `msdb..sysjobs`, or
`msdb..sysjobsteps` were intentionally not reproduced as executable cleanup. Direct DML
against SQL Server system catalogs is unsupported. The library provides inspection and
supported stored-procedure alternatives where appropriate.

The `sys.tables`, `sys.columns`, `sys.schemas`, and `ALTER DATABASE ... WITH ROLLBACK
IMMEDIATE` examples in the original notes target newer SQL Server versions and are not
used as SQL Server 2000 commands. The exported scripts use SQL Server 2000-era catalogs
and syntax instead.

## SUSPECT recovery safety

This build deliberately does NOT automatically clear the SUSPECT flag, edit master..sysdatabases, restart SQL Server, rename/delete log files, or execute undocumented DBCC REBUILD_LOG.

A SUSPECT database can result from failed log redo, missing/corrupt logs, damaged data pages, storage failure, or metadata corruption. The correct recovery path depends on the actual cause. sp_resetstatus only clears a status flag; it does not repair the underlying problem. REPAIR_ALLOW_DATA_LOSS is not a universal SUSPECT recovery method.

The next stage will add ERRORLOG collection and classification, file availability checks, controlled offline copies, and separately confirmed legacy recovery procedures. Do not run destructive recovery on production files without verified offline copies.

## Build

Open SQL2000-Recovery-Assistant.csproj in Visual Studio 2008 or build with the .NET Framework 2.0 compiler/toolchain.

Output: bin\Release\SQL2000-Recovery-Assistant.exe

## Run

Run the EXE and enter the SQL Server host, SQL login, password, and database name. A backup path is interpreted by the SQL Server service machine, not necessarily the computer running this EXE. SQL login typically needs sysadmin privileges for full diagnostics, backup, and repair.

## Compatibility

- C# 2.0 syntax
- .NET Framework 2.0
- System.Data.SqlClient
- SQL Server 2000 system catalogs and commands

This is an early development build. Test only on disposable database copies first.