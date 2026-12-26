using System;
using System.Data;
using System.Data.SqlClient;

namespace SQL2000RecoveryAssistant
{
    // SQL Server 2000 SUSPECT recovery is deliberately staged. This class never
    // edits sysdatabases status bits and never rebuilds a transaction log automatically.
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
                Console.WriteLine("  [2] Enable SQL Server 2000 EMERGENCY mode");
                Console.WriteLine("  [3] Run CHECKDB with REPAIR_ALLOW_DATA_LOSS (destructive)");
                Console.WriteLine("  [4] Disable EMERGENCY mode");
                Console.WriteLine("  [0] Return to main menu");
                Console.Write("\n  Select an option: ");
                string choice = Console.ReadLine();
                if (choice == "0") return;
                try
                {
                    if (choice == "1") Diagnose(c, db, log);
                    else if (choice == "2") SetEmergency(c, db, true, log);
                    else if (choice == "3") Repair(c, db, log);
                    else if (choice == "4") SetEmergency(c, db, false, log);
                    else Console.WriteLine("  Invalid selection.");
                }
                catch (Exception ex)
                {
                    Console.ForegroundColor = ConsoleColor.Red;
                    Console.WriteLine("  Recovery step failed: " + ex.Message);
                    Console.ResetColor();
                    log("SUSPECT RECOVERY ERROR: " + ex.ToString());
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
            Console.WriteLine("  Before any repair: stop SQL Server and make separate copies of every MDF/NDF/LDF.");
            Console.WriteLine("  Also preserve ERRORLOG and identify the original I/O, disk, or recovery failure.");
            log("SUSPECT diagnosis completed for " + db + "; status=" + row["DbStatus"] + "; status bits=" + row["status"]);
        }

        private static void SetEmergency(SqlConnection c, string db, bool enable, Action<string> log)
        {
            string state = enable ? "true" : "false";
            string action = enable ? "enable" : "disable";
            Console.WriteLine("This will " + action + " EMERGENCY mode for " + db + ".");
            Console.WriteLine("EMERGENCY mode changes database accessibility and is not a substitute for a file-level backup.");
            Console.Write("  Type " + (enable ? "ENABLE EMERGENCY " : "DISABLE EMERGENCY ") + db + " to continue: ");
            if (Console.ReadLine() != (enable ? "ENABLE EMERGENCY " : "DISABLE EMERGENCY ") + db)
            { Console.WriteLine("  Cancelled."); return; }
            Execute(c, "EXEC master.dbo.sp_dboption N'" + Lit(db) + "', N'emergency mode', N'" + state + "'");
            log("Set EMERGENCY mode " + state + " for " + db);
            Console.WriteLine("  EMERGENCY mode command completed. Refresh diagnosis and review SQL Server messages.");
        }

        private static void Repair(SqlConnection c, string db, Action<string> log)
        {
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine("  DESTRUCTIVE OPERATION: REPAIR_ALLOW_DATA_LOSS may deallocate pages or delete rows.");
            Console.ResetColor();
            Console.WriteLine("  Do not proceed unless you have offline copies of all database files.");
            Console.WriteLine("  This action does not rebuild a missing/corrupt transaction log.");
            Console.Write("  Type REPAIR WITH DATA LOSS " + db + " to continue: ");
            if (Console.ReadLine() != "REPAIR WITH DATA LOSS " + db) { Console.WriteLine("  Cancelled."); return; }
            Console.Write("  Confirm that offline copies of MDF/NDF/LDF exist. Type FILES COPIED: ");
            if (Console.ReadLine() != "FILES COPIED") { Console.WriteLine("  Cancelled."); return; }

            log("Operator confirmed CHECKDB REPAIR_ALLOW_DATA_LOSS for " + db);
            Execute(c, "EXEC master.dbo.sp_dboption N'" + Lit(db) + "', N'single user', N'true'");
            try
            {
                RunDbcc(c, "DBCC CHECKDB (" + Q(db) + ", REPAIR_ALLOW_DATA_LOSS) WITH ALL_ERRORMSGS", log);
            }
            finally
            {
                Console.WriteLine();
                Console.WriteLine("  The database may remain in SINGLE_USER/EMERGENCY mode.");
                Console.WriteLine("  Do not force MULTI_USER until CHECKDB completes and the state is reviewed.");
            }
            log("CHECKDB REPAIR_ALLOW_DATA_LOSS command completed for " + db);
        }

        private static void RunDbcc(SqlConnection c, string sql, Action<string> log)
        {
            SqlInfoMessageEventHandler handler = delegate(object sender, SqlInfoMessageEventArgs e)
            { foreach (SqlError error in e.Errors) { Console.WriteLine("  " + error.Message); log("DBCC: " + error.Message); } };
            c.InfoMessage += handler;
            try
            {
                using (SqlCommand cmd = c.CreateCommand())
                {
                    cmd.CommandText = sql; cmd.CommandTimeout = 0;
                    using (SqlDataReader reader = cmd.ExecuteReader())
                        do { while (reader.Read()) for (int i = 0; i < reader.FieldCount; i++)
                            if (!reader.IsDBNull(i)) Console.WriteLine("  " + Convert.ToString(reader.GetValue(i))); }
                        while (reader.NextResult());
                }
            }
            finally { c.InfoMessage -= handler; }
        }

        private static DataTable Query(SqlConnection c, string sql)
        {
            DataTable t = new DataTable();
            using (SqlCommand cmd = c.CreateCommand())
            { cmd.CommandText = sql; cmd.CommandTimeout = 0; using (SqlDataAdapter a = new SqlDataAdapter(cmd)) a.Fill(t); }
            return t;
        }
        private static int Execute(SqlConnection c, string sql)
        { using (SqlCommand cmd = c.CreateCommand()) { cmd.CommandText = sql; cmd.CommandTimeout = 0; return cmd.ExecuteNonQuery(); } }
        private static string Q(string value) { return "[" + value.Replace("]", "]]") + "]"; }
        private static string Lit(string value) { return value.Replace("'", "''"); }
    }
}