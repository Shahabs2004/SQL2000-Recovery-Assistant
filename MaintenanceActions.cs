using System;
using System.Data;
using System.Data.SqlClient;

namespace SQL2000RecoveryAssistant
{
    internal sealed class MaintenanceActions
    {
        public static void RunMenu(SqlConnection connection, string database, Action<string> log)
        {
            while (true)
            {
                Console.WriteLine();
                Console.ForegroundColor = ConsoleColor.Cyan;
                Console.WriteLine("  DATABASE MAINTENANCE");
                Console.ResetColor();
                Console.WriteLine("  [1] Find and drop replication conflict tables");
                Console.WriteLine("  [2] Remove replication configuration");
                Console.WriteLine("  [3] Run CHECKDB with REPAIR_REBUILD");
                Console.WriteLine("  [4] Remove SQL Agent jobs from an old server");
                Console.WriteLine("  [5] Rename registered SQL Server name");
                Console.WriteLine("  [0] Return to main menu");
                Console.Write("\n  Select an option: ");
                string choice = Console.ReadLine();
                if (choice == "0") return;
                try
                {
                    if (choice == "1") DropConflictTables(connection, database, log);
                    else if (choice == "2") RemoveReplication(connection, database, log);
                    else if (choice == "3") RepairRebuild(connection, database, log);
                    else if (choice == "4") RemoveOldAgentJobs(connection, log);
                    else if (choice == "5") RenameServer(connection, log);
                    else Console.WriteLine("  Invalid selection.");
                }
                catch (Exception ex)
                {
                    Console.ForegroundColor = ConsoleColor.Red;
                    Console.WriteLine("  Operation failed: " + ex.Message);
                    Console.ResetColor();
                    log("MAINTENANCE ERROR: " + ex.ToString());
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
            try { RunDbcc(c, "DBCC CHECKDB (" + Q(db) + ", REPAIR_REBUILD) WITH ALL_ERRORMSGS", log); }
            finally
            {
                try { Execute(c, "EXEC sp_dboption N'" + Lit(db) + "', N'single user', N'false'"); }
                catch (Exception ex) { log("Could not restore MULTI_USER: " + ex.Message); }
            }
            log("Completed REPAIR_REBUILD attempt for " + db);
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

        private static void RunDbcc(SqlConnection c, string sql, Action<string> log)
        {
            SqlInfoMessageEventHandler handler = delegate(object sender, SqlInfoMessageEventArgs e)
            {
                foreach (SqlError error in e.Errors) { Console.WriteLine("  " + error.Message); log("DBCC: " + error.Message); }
            };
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