using System;
using System.Data;
using System.Data.SqlClient;
using System.Text.RegularExpressions;

namespace SQL2000RecoveryAssistant
{
    internal sealed class MaintenanceActions
    {
        public static void RunMenu(SqlConnection connection, string database, Action<string> log)
        {
            while (true)
            {
                Ui.Header("DATABASE MAINTENANCE", "Target database: " + database);
                Ui.MenuItem("1", "Find and drop replication conflict tables");
                Ui.MenuItem("2", "Remove replication configuration");
                Ui.MenuItem("3", "Run CHECKDB with REPAIR_REBUILD");
                Ui.MenuItem("4", "Remove SQL Agent jobs from an old server");
                Ui.MenuItem("5", "Rename registered SQL Server name");
                Ui.MenuItem("0", "Return to main menu");
                string choice = Ui.ReadChoice();
                if (choice == "0") return;
                try
                {
                    if (choice == "1") DropConflictTables(connection, database, log);
                    else if (choice == "2") RemoveReplication(connection, database, log);
                    else if (choice == "3") RepairRebuild(connection, database, log);
                    else if (choice == "4") RemoveOldAgentJobs(connection, log);
                    else if (choice == "5") RenameServer(connection, log);
                    else Ui.Warning("Invalid selection.");
                    Console.WriteLine();
                    Console.Write("  Press ENTER to continue...");
                    Console.ReadLine();
                }
                catch (Exception ex)
                {
                    Ui.Error("Operation failed: " + ex.Message);
                    log("MAINTENANCE ERROR: " + ex.ToString());
                    Console.Write("  Press ENTER to continue...");
                    Console.ReadLine();
                }
            }
        }

        private static void DropConflictTables(SqlConnection c, string db, Action<string> log)
        {
            Console.WriteLine("This requires an exclusive maintenance window. Matching tables will be dropped.");
            DataTable t = Query(c, "USE " + Q(db) + "; SELECT name FROM dbo.sysobjects WHERE xtype='U' AND name LIKE '%onflict[_]%'");
            if (t.Rows.Count == 0) { Console.WriteLine("No conflict tables found."); return; }
            for (int i = 0; i < t.Rows.Count; i++) Console.WriteLine("  " + Convert.ToString(t.Rows[i][0]));
            if (!Confirm("DROP CONFLICT TABLES")) return;
            for (int i = 0; i < t.Rows.Count; i++)
            {
                string name = Convert.ToString(t.Rows[i][0]);
                Execute(c, "USE " + Q(db) + "; DROP TABLE " + Q(name));
                log("Dropped conflict table " + db + "." + name);
                Console.WriteLine("  Dropped: " + name);
            }
        }

        private static void RemoveReplication(SqlConnection c, string db, Action<string> log)
        {
            Console.WriteLine("This removes replication configuration and related objects for this database.");
            if (!Confirm("REMOVE REPLICATION")) return;
            Execute(c, "EXEC master.dbo.sp_removedbreplication @dbname = N'" + Lit(db) + "'");
            log("Executed sp_removedbreplication for " + db);
            Console.WriteLine("Replication removal procedure completed.");
        }

        private static void RepairRebuild(SqlConnection c, string db, Action<string> log)
        {
            Console.WriteLine("REPAIR_REBUILD is intended for repairable issues that do not require data loss.");
            Console.WriteLine("Take a verified backup first. This requires exclusive database access.");
            if (!Confirm("REPAIR REBUILD")) return;
            Execute(c, "EXEC sp_dboption N'" + Lit(db) + "', N'single user', N'true'");
            try
            {
                Ui.Section("REPAIR_REBUILD");
                RunDbcc(c, "DBCC CHECKDB (" + Q(db) + ", REPAIR_REBUILD) WITH ALL_ERRORMSGS", log);
                Ui.Section("READ-ONLY VERIFICATION");
                bool verified = RunDbcc(c, "DBCC CHECKDB (" + Q(db) + ") WITH ALL_ERRORMSGS", log);
                object status = Scalar(c, "SELECT DATABASEPROPERTYEX(N'" + Lit(db) + "','Status')");
                if (verified && String.Equals(Convert.ToString(status), "ONLINE", StringComparison.OrdinalIgnoreCase))
                {
                    Execute(c, "EXEC sp_dboption N'" + Lit(db) + "', N'single user', N'false'");
                    Ui.Success("CHECKDB is clean; MULTI_USER restored.");
                    log("REPAIR_REBUILD verified clean; MULTI_USER restored for " + db);
                }
                else
                {
                    Ui.Error("Verification is not clean or database is not ONLINE. SINGLE_USER retained.");
                    log("REPAIR_REBUILD verification failed/inconclusive; status=" + Convert.ToString(status));
                }
            }
            catch
            {
                Console.WriteLine("  Operation failed. SINGLE_USER may remain set; inspect the log before retrying.");
                throw;
            }
        }

        private static void RemoveOldAgentJobs(SqlConnection c, Action<string> log)
        {
            string oldServer = Read("Old originating server name");
            if (oldServer.Length == 0) return;
            DataTable t = Query(c, "USE msdb; SELECT job_id,name FROM dbo.sysjobs WHERE originating_server=N'" + Lit(oldServer) + "'");
            if (t.Rows.Count == 0) { Console.WriteLine("No jobs found for that originating server."); return; }
            for (int i = 0; i < t.Rows.Count; i++) Console.WriteLine("  " + t.Rows[i]["name"] + " [" + t.Rows[i]["job_id"] + "]");
            Console.WriteLine("Jobs are removed using msdb.dbo.sp_delete_job.");
            if (!Confirm("DELETE OLD SERVER JOBS")) return;
            for (int i = 0; i < t.Rows.Count; i++)
            {
                string id = Convert.ToString(t.Rows[i]["job_id"]);
                Execute(c, "EXEC msdb.dbo.sp_delete_job @job_id='" + Lit(id) + "'");
                log("Deleted SQL Agent job " + id + " from originating server " + oldServer);
            }
        }

        private static void RenameServer(SqlConnection c, Action<string> log)
        {
            Console.WriteLine("Current registered server name: " + Convert.ToString(Scalar(c, "SELECT @@SERVERNAME")));
            DataTable t = Query(c, "EXEC master.dbo.sp_helpserver");
            for (int i = 0; i < t.Rows.Count; i++) Console.WriteLine("  Server entry: " + Convert.ToString(t.Rows[i][0]));
            string oldName = Read("Old registered server name");
            string newName = Read("New local server name");
            if (oldName.Length == 0 || newName.Length == 0) return;
            if (!Confirm("RENAME SERVER")) return;
            Execute(c, "EXEC master.dbo.sp_dropserver @server=N'" + Lit(oldName) + "'");
            Execute(c, "EXEC master.dbo.sp_addserver @server=N'" + Lit(newName) + "', @local='local'");
            log("Changed registered server name from " + oldName + " to " + newName + ". SQL Server restart required.");
            Console.WriteLine("Name updated. Restart SQL Server during a maintenance window.");
        }

        private static bool RunDbcc(SqlConnection c, string sql, Action<string> log)
        {
            bool summaryFound = false;
            bool cleanSummary = false;
            SqlInfoMessageEventHandler handler = delegate(object sender, SqlInfoMessageEventArgs e)
            {
                foreach (SqlError error in e.Errors)
                {
                    string message = error.Message == null ? "" : error.Message;
                    Console.WriteLine("  " + message);
                    log("DBCC: " + message);
                    CaptureSummary(message, ref summaryFound, ref cleanSummary);
                }
            };
            c.InfoMessage += handler;
            try
            {
                using (SqlCommand cmd = c.CreateCommand())
                {
                    cmd.CommandText = sql; cmd.CommandTimeout = 0;
                    using (SqlDataReader reader = cmd.ExecuteReader())
                    {
                        do
                        {
                            while (reader.Read())
                                for (int i = 0; i < reader.FieldCount; i++)
                                    if (!reader.IsDBNull(i))
                                    {
                                        string value = Convert.ToString(reader.GetValue(i));
                                        Console.WriteLine("  " + value);
                                        CaptureSummary(value, ref summaryFound, ref cleanSummary);
                                    }
                        }
                        while (reader.NextResult());
                    }
                }
            }
            finally { c.InfoMessage -= handler; }
            if (!summaryFound) { Ui.Warning("CHECKDB summary not detected; result is inconclusive."); return false; }
            if (!cleanSummary) { Ui.Warning("CHECKDB reports remaining errors."); return false; }
            Ui.Success("CHECKDB reports zero allocation and consistency errors.");
            return true;
        }

        private static void CaptureSummary(string message, ref bool found, ref bool clean)
        {
            if (Regex.IsMatch(message, @"CHECKDB found\\s+\\d+ allocation errors and\\s+\\d+ consistency errors", RegexOptions.IgnoreCase))
            {
                found = true;
                clean = Regex.IsMatch(message, @"CHECKDB found\\s+0 allocation errors and\\s+0 consistency errors", RegexOptions.IgnoreCase);
            }
        }

        private static DataTable Query(SqlConnection c, string sql)
        {
            DataTable t = new DataTable();
            using (SqlCommand cmd = c.CreateCommand())
            { cmd.CommandText = sql; cmd.CommandTimeout = 0; using (SqlDataAdapter a = new SqlDataAdapter(cmd)) a.Fill(t); }
            return t;
        }
        private static object Scalar(SqlConnection c, string sql)
        { using (SqlCommand cmd = c.CreateCommand()) { cmd.CommandText = sql; cmd.CommandTimeout = 0; return cmd.ExecuteScalar(); } }
        private static int Execute(SqlConnection c, string sql)
        { using (SqlCommand cmd = c.CreateCommand()) { cmd.CommandText = sql; cmd.CommandTimeout = 0; return cmd.ExecuteNonQuery(); } }
        private static bool Confirm(string phrase)
        { Console.Write("  Type " + phrase + " to confirm: "); return Console.ReadLine() == phrase; }
        private static string Read(string prompt)
        { Console.Write("  " + prompt + ": "); string value = Console.ReadLine(); return value == null ? "" : value.Trim(); }
        private static string Q(string value) { return "[" + value.Replace("]", "]]") + "]"; }
        private static string Lit(string value) { return value.Replace("'", "''"); }
    }
}