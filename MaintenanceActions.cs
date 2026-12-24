using System;
using System.Data;
using System.Data.SqlClient;

namespace SQL2000RecoveryAssistant
{
    internal sealed class MaintenanceActions
    {
        internal delegate void LogHandler(string message);
        public static void RunMenu(SqlConnection connection, string database, LogHandler log)
        {
            while (true)
            {
                Console.WriteLine();
                Console.WriteLine("========== WORKFLOW / DATABASE MAINTENANCE ==========");
                Console.WriteLine("1. Find and drop replication conflict tables");
                Console.WriteLine("2. Remove replication configuration (sp_removedbreplication)");
                Console.WriteLine("3. Run CHECKDB with REPAIR_REBUILD");
                Console.WriteLine("4. Change matching columns to NVARCHAR(255)");
                Console.WriteLine("5. Trim all VARCHAR columns");
                Console.WriteLine("6. Remove SQL Agent jobs from old server");
                Console.WriteLine("7. SATNA: delete invalid behrtgsmsg rows");
                Console.WriteLine("8. Rename registered SQL Server name");
                Console.WriteLine("0. Return to main menu");
                Console.Write("Select: ");
                string choice = Console.ReadLine();
                if (choice == "0") return;
                try
                {
                    if (choice == "1") DropConflictTables(connection, database, log);
                    else if (choice == "2") RemoveReplication(connection, database, log);
                    else if (choice == "3") RepairRebuild(connection, database, log);
                    else if (choice == "4") AlterMatchingColumns(connection, database, log);
                    else if (choice == "5") TrimVarcharColumns(connection, database, log);
                    else if (choice == "6") RemoveOldAgentJobs(connection, log);
                    else if (choice == "7") SatnaCleanup(connection, database, log);
                    else if (choice == "8") RenameServer(connection, log);
                    else Console.WriteLine("Invalid selection.");
                }
                catch (Exception ex)
                {
                    Console.WriteLine("Operation failed: " + ex.Message);
                    log("MAINTENANCE ERROR: " + ex.ToString());
                }
            }
        }

        private static void DropConflictTables(SqlConnection c, string db, Action<string> log)
        {
            Console.WriteLine("This requires an exclusive maintenance window. All matching tables will be dropped.");
            string sql = "USE " + Q(db) + "; SELECT name FROM dbo.sysobjects WHERE xtype='U' AND name LIKE '%onflict[_]%'";
            DataTable t = Query(c, sql);
            if (t.Rows.Count == 0) { Console.WriteLine("No conflict tables found."); return; }
            for (int i = 0; i < t.Rows.Count; i++) Console.WriteLine("  " + Convert.ToString(t.Rows[i][0]));
            if (!Confirm("DROP ALL listed tables in database " + db + "? Type DROP CONFLICT TABLES")) return;
            for (int i = 0; i < t.Rows.Count; i++)
            {
                string name = Convert.ToString(t.Rows[i][0]);
                Execute(c, "USE " + Q(db) + "; DROP TABLE " + Q(name));
                log("Dropped conflict table " + db + "." + name);
                Console.WriteLine("Dropped: " + name);
            }
        }

        private static void RemoveReplication(SqlConnection c, string db, Action<string> log)
        {
            Console.WriteLine("This removes replication configuration and related replication objects for this database.");
            if (!Confirm("Proceed with sp_removedbreplication for " + db + "? Type REMOVE REPLICATION")) return;
            Execute(c, "EXEC master.dbo.sp_removedbreplication @dbname = N'" + Lit(db) + "'");
            log("Executed sp_removedbreplication for " + db);
            Console.WriteLine("Replication removal procedure completed.");
        }

        private static void RepairRebuild(SqlConnection c, string db, Action<string> log)
        {
            Console.WriteLine("REPAIR_REBUILD is intended for repairable issues that do not require data loss.");
            Console.WriteLine("Take a verified backup first. This requires exclusive database access.");
            if (!Confirm("Run DBCC CHECKDB REPAIR_REBUILD on " + db + "? Type REPAIR REBUILD")) return;
            Execute(c, "EXEC sp_dboption N'" + Lit(db) + "', N'single user', N'true'");
            try
            {
                RunDbcc(c, "DBCC CHECKDB (" + Q(db) + ", REPAIR_REBUILD) WITH ALL_ERRORMSGS", log);
            }
            finally
            {
                try { Execute(c, "EXEC sp_dboption N'" + Lit(db) + "', N'single user', N'false'"); }
                catch (Exception ex) { log("Could not restore MULTI_USER after REPAIR_REBUILD: " + ex.Message); }
            }
            log("Completed REPAIR_REBUILD attempt for " + db);
        }

        private static void AlterMatchingColumns(SqlConnection c, string db, Action<string> log)
        {
            string pattern = Read("Column name pattern (default %RecordUser%)");
            if (pattern.Length == 0) pattern = "%RecordUser%";
            string sql = "USE " + Q(db) + "; SELECT TABLE_SCHEMA, TABLE_NAME, COLUMN_NAME, IS_NULLABLE " +
                "FROM INFORMATION_SCHEMA.COLUMNS c INNER JOIN INFORMATION_SCHEMA.TABLES t ON c.TABLE_SCHEMA=t.TABLE_SCHEMA AND c.TABLE_NAME=t.TABLE_NAME " +
                "WHERE t.TABLE_TYPE='BASE TABLE' AND c.COLUMN_NAME LIKE N'" + Lit(pattern) + "' ORDER BY c.TABLE_SCHEMA,c.TABLE_NAME";
            DataTable t = Query(c, sql);
            if (t.Rows.Count == 0) { Console.WriteLine("No matching columns."); return; }
            for (int i = 0; i < t.Rows.Count; i++)
                Console.WriteLine(t.Rows[i]["TABLE_SCHEMA"] + "." + t.Rows[i]["TABLE_NAME"] + "." +
                    t.Rows[i]["COLUMN_NAME"] + " (" + t.Rows[i]["IS_NULLABLE"] + ")");
            Console.WriteLine("Each matching column will be changed to NVARCHAR(255).");
            Console.WriteLine("Check indexes, constraints, dependencies, existing data length and application expectations.");
            if (!Confirm("Alter all listed columns? Type ALTER COLUMNS")) return;
            for (int i = 0; i < t.Rows.Count; i++)
            {
                string schema = Convert.ToString(t.Rows[i]["TABLE_SCHEMA"]);
                string table = Convert.ToString(t.Rows[i]["TABLE_NAME"]);
                string column = Convert.ToString(t.Rows[i]["COLUMN_NAME"]);
                string nullable = Convert.ToString(t.Rows[i]["IS_NULLABLE"]);
                string alter = "USE " + Q(db) + "; ALTER TABLE " + Q(schema) + "." + Q(table) +
                    " ALTER COLUMN " + Q(column) + " NVARCHAR(255) " + (nullable == "YES" ? "NULL" : "NOT NULL");
                Execute(c, alter);
                log("Altered " + db + "." + schema + "." + table + "." + column + " to NVARCHAR(255)");
                Console.WriteLine("Altered: " + schema + "." + table + "." + column);
            }
        }

        private static void TrimVarcharColumns(SqlConnection c, string db, Action<string> log)
        {
            DataTable t = Query(c, "USE " + Q(db) + "; SELECT c.TABLE_SCHEMA,c.TABLE_NAME,c.COLUMN_NAME FROM INFORMATION_SCHEMA.COLUMNS c " +
                "INNER JOIN INFORMATION_SCHEMA.TABLES t ON c.TABLE_SCHEMA=t.TABLE_SCHEMA AND c.TABLE_NAME=t.TABLE_NAME " +
                "WHERE t.TABLE_TYPE='BASE TABLE' AND c.DATA_TYPE='varchar' ORDER BY c.TABLE_SCHEMA,c.TABLE_NAME,c.ORDINAL_POSITION");
            Console.WriteLine("Found " + t.Rows.Count + " VARCHAR columns.");
            if (t.Rows.Count == 0) return;
            Console.WriteLine("This updates application data in every VARCHAR column. Review and backup first.");
            if (!Confirm("Trim all VARCHAR columns in " + db + "? Type TRIM ALL VARCHAR")) return;
            for (int i = 0; i < t.Rows.Count; i++)
            {
                string schema = Convert.ToString(t.Rows[i]["TABLE_SCHEMA"]);
                string table = Convert.ToString(t.Rows[i]["TABLE_NAME"]);
                string column = Convert.ToString(t.Rows[i]["COLUMN_NAME"]);
                string qcol = Q(column);
                string sql = "USE " + Q(db) + "; UPDATE " + Q(schema) + "." + Q(table) +
                    " SET " + qcol + " = LTRIM(RTRIM(" + qcol + ")) WHERE " + qcol +
                    " IS NOT NULL AND " + qcol + " <> LTRIM(RTRIM(" + qcol + "))";
                int changed = Execute(c, sql);
                log("Trimmed " + changed + " values in " + schema + "." + table + "." + column);
                if (changed > 0) Console.WriteLine(schema + "." + table + "." + column + ": " + changed + " rows");
            }
        }

        private static void RemoveOldAgentJobs(SqlConnection c, Action<string> log)
        {
            string oldServer = Read("Old originating server name");
            if (oldServer.Length == 0) return;
            DataTable t = Query(c, "USE msdb; SELECT job_id,name FROM dbo.sysjobs WHERE originating_server=N'" + Lit(oldServer) + "'");
            if (t.Rows.Count == 0) { Console.WriteLine("No jobs found for that originating server."); return; }
            for (int i = 0; i < t.Rows.Count; i++) Console.WriteLine(t.Rows[i]["name"] + " [" + t.Rows[i]["job_id"] + "]");
            Console.WriteLine("Jobs will be removed using msdb.dbo.sp_delete_job, not direct system-table DELETE.");
            if (!Confirm("Delete these SQL Agent jobs? Type DELETE OLD SERVER JOBS")) return;
            for (int i = 0; i < t.Rows.Count; i++)
            {
                string id = Convert.ToString(t.Rows[i]["job_id"]);
                Execute(c, "EXEC msdb.dbo.sp_delete_job @job_id='" + Lit(id) + "'");
                log("Deleted SQL Agent job " + id + " from originating server " + oldServer);
            }
        }

        private static void SatnaCleanup(SqlConnection c, string db, Action<string> log)
        {
            string sql = "USE " + Q(db) + "; SELECT COUNT(*) FROM dbo.behrtgsmsg WHERE LEN(sndaccnum)<3 AND amountsgn='+'";
            object count = Scalar(c, sql);
            Console.WriteLine("Rows matching the SATNA cleanup condition: " + Convert.ToString(count));
            Console.WriteLine("This permanently deletes matching business records.");
            if (!Confirm("Delete these rows from " + db + ".dbo.behrtgsmsg? Type DELETE SATNA ROWS")) return;
            int deleted = Execute(c, "USE " + Q(db) + "; DELETE FROM dbo.behrtgsmsg WHERE LEN(sndaccnum)<3 AND amountsgn='+'");
            log("SATNA cleanup deleted " + deleted + " rows from " + db + ".dbo.behrtgsmsg");
            Console.WriteLine("Deleted rows: " + deleted);
        }

        private static void RenameServer(SqlConnection c, Action<string> log)
        {
            object current = Scalar(c, "SELECT @@SERVERNAME");
            Console.WriteLine("Current registered server name: " + Convert.ToString(current));
            DataTable t = Query(c, "EXEC master.dbo.sp_helpserver");
            for (int i = 0; i < t.Rows.Count; i++)
                Console.WriteLine("Server entry: " + Convert.ToString(t.Rows[i][0]));
            string oldName = Read("Old registered server name");
            string newName = Read("New local server name");
            if (oldName.Length == 0 || newName.Length == 0) return;
            if (!Confirm("Change SQL Server registered name from " + oldName + " to " + newName + "? Type RENAME SERVER")) return;
            Execute(c, "EXEC master.dbo.sp_dropserver @server=N'" + Lit(oldName) + "'");
            Execute(c, "EXEC master.dbo.sp_addserver @server=N'" + Lit(newName) + "', @local='local'");
            log("Changed registered server name from " + oldName + " to " + newName + ". SQL Server restart required.");
            Console.WriteLine("Name updated. Restart the SQL Server service during a maintenance window.");
        }

        private static void RunDbcc(SqlConnection c, string sql, Action<string> log)
        {
            SqlInfoMessageEventHandler handler = delegate(object sender, SqlInfoMessageEventArgs e)
            {
                foreach (SqlError error in e.Errors)
                {
                    Console.WriteLine(error.Message);
                    log("DBCC: " + error.Message);
                }
            };
            c.InfoMessage += handler;
            try
            {
                using (SqlCommand cmd = c.CreateCommand())
                {
                    cmd.CommandText = sql;
                    cmd.CommandTimeout = 0;
                    using (SqlDataReader reader = cmd.ExecuteReader())
                    {
                        do { while (reader.Read()) for (int i = 0; i < reader.FieldCount; i++)
                            if (!reader.IsDBNull(i)) Console.WriteLine(Convert.ToString(reader.GetValue(i))); }
                        while (reader.NextResult());
                    }
                }
            }
            finally { c.InfoMessage -= handler; }
        }

        private static DataTable Query(SqlConnection c, string sql)
        {
            DataTable t = new DataTable();
            using (SqlCommand cmd = c.CreateCommand())
            {
                cmd.CommandText = sql;
                cmd.CommandTimeout = 0;
                using (SqlDataAdapter a = new SqlDataAdapter(cmd)) a.Fill(t);
            }
            return t;
        }

        private static object Scalar(SqlConnection c, string sql)
        {
            using (SqlCommand cmd = c.CreateCommand())
            {
                cmd.CommandText = sql;
                cmd.CommandTimeout = 0;
                return cmd.ExecuteScalar();
            }
        }

        private static int Execute(SqlConnection c, string sql)
        {
            using (SqlCommand cmd = c.CreateCommand())
            {
                cmd.CommandText = sql;
                cmd.CommandTimeout = 0;
                return cmd.ExecuteNonQuery();
            }
        }

        private static bool Confirm(string prompt)
        {
            Console.WriteLine(prompt);
            Console.Write("Confirmation: ");
            return Console.ReadLine() == prompt.Substring(prompt.LastIndexOf("Type ") + 5);
        }

        private static string Read(string prompt)
        {
            Console.Write(prompt + ": ");
            string value = Console.ReadLine();
            return value == null ? "" : value.Trim();
        }

        private static string Q(string value) { return "[" + value.Replace("]", "]]") + "]"; }
        private static string Lit(string value) { return value.Replace("'", "''"); }
    }
}