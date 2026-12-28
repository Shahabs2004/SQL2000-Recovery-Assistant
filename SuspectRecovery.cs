using System;
using System.Data;
using System.Data.SqlClient;
using System.Text.RegularExpressions;

namespace SQL2000RecoveryAssistant
{
    // SQL Server 2000 has no supported EMERGENCY database state.
    // This workflow only runs the documented single-user + CHECKDB repair path.
    // It deliberately does not edit master..sysdatabases or invoke undocumented DBCC REBUILD_LOG.
    internal sealed class SuspectRecovery
    {
        public static void RunMenu(SqlConnection c, string db, Action<string> log)
        {
            while (true)
            {
                Console.WriteLine();
                Console.ForegroundColor = ConsoleColor.Yellow;
                Console.WriteLine("  SUSPECT DATABASE RECOVERY");
                Console.ResetColor();
                Console.WriteLine("  Target database: " + db);
                Console.WriteLine("  [1] Diagnose database state and list database files");
                Console.WriteLine("  [2] Run guided automated CHECKDB repair (REPAIR_ALLOW_DATA_LOSS)");
                Console.WriteLine("  [0] Return to main menu");
                Console.Write("\n  Select an option: ");
                string choice = Console.ReadLine();
                if (choice == "0") return;
                try
                {
                    if (choice == "1") Diagnose(c, db, log);
                    else if (choice == "2") AutomatedRepair(c, db, log);
                    else Console.WriteLine("  Invalid selection.");
                    Ui.Pause();
                }
                catch (Exception ex)
                {
                    Console.ForegroundColor = ConsoleColor.Red;
                    Console.WriteLine("  Recovery step failed: " + ex.Message);
                    Console.ResetColor();
                    log("SUSPECT RECOVERY ERROR: " + ex.ToString());
                    Ui.Pause();
                }
            }
        }

        private static void Diagnose(SqlConnection c, string db, Action<string> log)
        {
            DataTable state = Query(c, "SELECT name, status, DATABASEPROPERTYEX(name,'Status') AS DbStatus, DATABASEPROPERTYEX(name,'UserAccess') AS UserAccess FROM master..sysdatabases WHERE name=N'" + Lit(db) + "'");
            if (state.Rows.Count == 0) throw new ApplicationException("Database was not found in master..sysdatabases.");
            DataRow row = state.Rows[0];
            Console.WriteLine();
            Console.WriteLine("  Name:        " + row["name"]);
            Console.WriteLine("  Status bits: " + row["status"]);
            Console.WriteLine("  DB status:   " + row["DbStatus"]);
            Console.WriteLine("  User access: " + row["UserAccess"]);
            Console.WriteLine();
            Console.WriteLine("  Database files (copy while SQL Server service is stopped):");
            DataTable files = Query(c, "SELECT name, filename, CASE WHEN status & 0x40 = 0x40 THEN 'LOG' ELSE 'DATA/OTHER' END AS FileType FROM master..sysaltfiles WHERE dbid=DB_ID(N'" + Lit(db) + "') ORDER BY fileid");
            for (int i = 0; i < files.Rows.Count; i++)
                Console.WriteLine("  " + files.Rows[i]["FileType"] + " | " + files.Rows[i]["name"] + " | " + files.Rows[i]["filename"]);
            Console.WriteLine();
            Console.WriteLine("  Stop SQL Server and copy every MDF/NDF/LDF before attempting repair.");
            Console.WriteLine("  Preserve ERRORLOG and resolve disk/controller/I/O problems first.");
            Console.WriteLine("  SQL Server 2000 has no supported EMERGENCY mode. Log rebuilding with DBCC REBUILD_LOG is undocumented and is not automated here.");
            log("SUSPECT diagnosis completed for " + db + "; status=" + row["DbStatus"] + "; status bits=" + row["status"]);
        }

        private static void AutomatedRepair(SqlConnection c, string db, Action<string> log)
        {
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine();
            Console.WriteLine("  LAST-RESORT REPAIR - DATA LOSS IS POSSIBLE");
            Console.ResetColor();
            Console.WriteLine("This single confirmation authorizes the following sequence:");
            Console.WriteLine("  1. Set the database to SINGLE_USER.");
            Console.WriteLine("  2. Run DBCC CHECKDB with REPAIR_ALLOW_DATA_LOSS.");
            Console.WriteLine("  3. Run a read-only CHECKDB verification.");
            Console.WriteLine("  4. Attempt to restore MULTI_USER only if repair and verification complete.");
            Console.WriteLine();
            Console.WriteLine("This does NOT make a backup. Stop SQL Server and copy all database files first.");
            Console.WriteLine("This does NOT rebuild a missing/corrupt log. SQL Server 2000's DBCC REBUILD_LOG is undocumented.");
            Console.Write("Confirm you have offline copies. Type FULL REPAIR " + db + " FILES COPIED: ");
            if (Console.ReadLine() != "FULL REPAIR " + db + " FILES COPIED")
            {
                Console.WriteLine("  Cancelled; no database changes made.");
                return;
            }

            bool repairCompleted = false;
            log("Operator authorized full CHECKDB repair sequence for " + db);
            try
            {
                Execute(c, "EXEC master.dbo.sp_dboption N'" + Lit(db) + "', N'single user', N'true'");
                log("Set SINGLE_USER for " + db);
                Console.WriteLine("\n  [1/3] Running REPAIR_ALLOW_DATA_LOSS...");
                RunDbcc(c, "DBCC CHECKDB (" + Q(db) + ", REPAIR_ALLOW_DATA_LOSS) WITH ALL_ERRORMSGS", log);
                repairCompleted = true;

                Console.WriteLine("\n  [2/3] Running post-repair CHECKDB...");
                bool verificationPassed = RunDbcc(c, "DBCC CHECKDB (" + Q(db) + ") WITH ALL_ERRORMSGS", log);
                Console.WriteLine("\n  [3/3] Checking database state...");
                DataTable status = Query(c, "SELECT DATABASEPROPERTYEX(N'" + Lit(db) + "','Status') AS DbStatus");
                string dbStatus = status.Rows.Count == 0 ? "UNKNOWN" : Convert.ToString(status.Rows[0]["DbStatus"]);
                Console.WriteLine("  Database status: " + dbStatus);
                log("Post-repair database status for " + db + ": " + dbStatus);

                if (repairCompleted && verificationPassed && String.Compare(dbStatus, "ONLINE", true) == 0)
                {
                    Execute(c, "EXEC master.dbo.sp_dboption N'" + Lit(db) + "', N'single user', N'false'");
                    Console.WriteLine("  CHECKDB verification is clean; MULTI_USER restored.");
                    log("CHECKDB verification passed; restored MULTI_USER for " + db);
                }
                else
                {
                    Console.ForegroundColor = ConsoleColor.Red;
                    Console.WriteLine("  Verification was not conclusively clean or the database is not ONLINE.");
                    Console.WriteLine("  SINGLE_USER was deliberately retained for manual investigation.");
                    Console.ResetColor();
                    log("Did not restore MULTI_USER. repairCompleted=" + repairCompleted +
                        "; verificationPassed=" + verificationPassed + "; status=" + dbStatus);
                }
                Console.WriteLine();
                Console.WriteLine("  IMPORTANT: validate application data and relationships, then take a new full backup.");
            }
            catch
            {
                Console.WriteLine();
                Console.WriteLine("  Repair sequence did not complete. The database may remain SINGLE_USER or unavailable.");
                Console.WriteLine("  Do not repeatedly retry. Preserve the files and review the complete log.");
                throw;
            }
        }

        // Require CHECKDB's explicit zero/zero summary; missing or non-zero output fails closed.
        private static bool RunDbcc(SqlConnection c, string sql, Action<string> log)
        {
            bool summaryFound = false;
            bool cleanSummaryFound = false;
            SqlInfoMessageEventHandler handler = delegate(object sender, SqlInfoMessageEventArgs e)
            {
                foreach (SqlError error in e.Errors)
                {
                    string message = error.Message == null ? String.Empty : error.Message;
                    Console.WriteLine("  " + message);
                    log("DBCC: " + message);
                    if (Regex.IsMatch(message, @"CHECKDB found\s+\d+ allocation errors and\s+\d+ consistency errors", RegexOptions.IgnoreCase))
                    {
                        summaryFound = true;
                        cleanSummaryFound = Regex.IsMatch(message, @"CHECKDB found\s+0 allocation errors and\s+0 consistency errors", RegexOptions.IgnoreCase);
                    }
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
                        do
                        {
                            while (reader.Read())
                                for (int i = 0; i < reader.FieldCount; i++)
                                    if (!reader.IsDBNull(i))
                                    {
                                        string value = Convert.ToString(reader.GetValue(i));
                                        Console.WriteLine("  " + value);
                                        if (Regex.IsMatch(value, @"CHECKDB found\s+\d+ allocation errors and\s+\d+ consistency errors", RegexOptions.IgnoreCase))
                                        {
                                            summaryFound = true;
                                            cleanSummaryFound = Regex.IsMatch(value, @"CHECKDB found\s+0 allocation errors and\s+0 consistency errors", RegexOptions.IgnoreCase);
                                        }
                                    }
                        }
                        while (reader.NextResult());
                    }
                }
            }
            finally { c.InfoMessage -= handler; }

            if (!summaryFound)
            {
                Console.WriteLine("  CHECKDB summary was not detected; verification is inconclusive.");
                log("CHECKDB verification inconclusive: final summary not detected.");
                return false;
            }
            if (!cleanSummaryFound)
            {
                Console.WriteLine("  CHECKDB reported remaining allocation or consistency errors.");
                log("CHECKDB verification failed: non-zero errors remain.");
                return false;
            }
            log("CHECKDB reported zero allocation and zero consistency errors.");
            return true;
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

        private static int Execute(SqlConnection c, string sql)
        {
            using (SqlCommand cmd = c.CreateCommand())
            {
                cmd.CommandText = sql;
                cmd.CommandTimeout = 0;
                return cmd.ExecuteNonQuery();
            }
        }

        private static string Q(string value) { return "[" + value.Replace("]", "]]") + "]"; }
        private static string Lit(string value) { return value.Replace("'", "''"); }
    }
}