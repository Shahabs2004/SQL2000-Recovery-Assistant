using System;
using System.Data;
using System.Data.SqlClient;
using System.IO;
using System.Text;

namespace SQL2000RecoveryAssistant
{
    // Extended read-only diagnostics and script generation for SQL Server 2000.
    internal sealed class ExtendedToolkit
    {
        public static void RunMenu(SqlConnection c, string database, string folder, Action<string> log)
        {
            while (true)
            {
                Ui.Header("Extended administration", "Read-only monitoring and preview-only maintenance planning");
                Ui.Section("INTEGRITY AND PLANNING");
                Ui.MenuItem("1", "Object-level CHECKTABLE / CHECKFILEGROUP");
                Ui.MenuItem("2", "Generate index maintenance script (preview only)");
                Ui.MenuItem("3", "Backup history and recovery-chain overview");
                Ui.MenuItem("4", "Generate restore sequence script (preview only)");
                Ui.Section("MONITORING");
                Ui.MenuItem("5", "Active sessions and blocking snapshot");
                Ui.MenuItem("6", "SQL Agent job status and recent failures");
                Ui.MenuItem("7", "Transaction-log usage snapshot");
                Ui.MenuItem("8", "Database and file growth inventory");
                Ui.MenuItem("0", "Return");
                string choice = Ui.ReadChoice();
                try
                {
                    if (choice == "0") return;
                    if (choice == "1") CheckObject(c, database, log);
                    else if (choice == "2") GenerateIndexScript(c, database, folder, log);
                    else if (choice == "3") BackupHistory(c, database, log);
                    else if (choice == "4") GenerateRestoreScript(c, database, folder, log);
                    else if (choice == "5") ShowSessions(c, log);
                    else if (choice == "6") ShowAgentJobs(c, log);
                    else if (choice == "7") ShowLogSpace(c, log);
                    else if (choice == "8") ShowGrowth(c, log);
                    else Ui.Warning("Invalid selection.");
                    Ui.Pause();
                }
                catch (Exception ex)
                {
                    Ui.Error("Extended operation failed: " + ex.Message);
                    log("EXTENDED TOOLKIT ERROR: " + ex.ToString());
                    Ui.Pause();
                }
            }
        }

        private static void CheckObject(SqlConnection c, string database, Action<string> log)
        {
            Console.WriteLine("1 = CHECKTABLE, 2 = CHECKFILEGROUP");
            string mode = Ui.ReadChoice();
            string sql;
            if (mode == "1")
            {
                string table = Ui.ReadRequired("Table name (optionally schema-qualified)");
                sql = "USE " + Q(database) + "; DBCC CHECKTABLE (N'" + Lit(table) + "') WITH ALL_ERRORMSGS";
            }
            else if (mode == "2")
            {
                string fg = Ui.ReadRequired("Filegroup name");
                sql = "USE " + Q(database) + "; DBCC CHECKFILEGROUP (N'" + Lit(fg) + "') WITH ALL_ERRORMSGS";
            }
            else return;
            Ui.Warning("Read-only integrity check. This does not repair data.");
            log("OBJECT CHECK START: " + sql);
            RunDbcc(c, sql, log);
        }

        private static void GenerateIndexScript(SqlConnection c, string database, string folder, Action<string> log)
        {
            string sql = "SELECT o.name AS TableName, i.name AS IndexName, i.indid, i.status " +
                "FROM " + Q(database) + "..sysobjects o JOIN " + Q(database) + "..sysindexes i ON o.id=i.id " +
                "WHERE o.type='U' AND i.indid BETWEEN 1 AND 254 AND i.name IS NOT NULL ORDER BY o.name, i.indid";
            DataTable t = Query(c, sql);
            StringBuilder b = new StringBuilder();
            b.AppendLine("-- PREVIEW ONLY: review and execute manually during an approved maintenance window.");
            b.AppendLine("-- DBCC DBREINDEX is available on SQL Server 2000; this script is not executed by the tool.");
            b.AppendLine("USE " + Q(database) + ";");
            for (int i = 0; i < t.Rows.Count; i++)
            {
                string table = Convert.ToString(t.Rows[i]["TableName"]);
                b.AppendLine("-- Index: " + Convert.ToString(t.Rows[i]["IndexName"]));
                b.AppendLine("-- DBCC DBREINDEX (N'" + Lit(table) + "', N'" +
                    Lit(Convert.ToString(t.Rows[i]["IndexName"])) + "', 0);");
            }
            string path = Path.Combine(folder, "Index-Maintenance-" + Safe(database) + "-" +
                DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".sql");
            Write(path, b.ToString());
            Ui.Success("Preview script exported: " + path);
            Console.WriteLine("  Index entries inventoried: " + t.Rows.Count);
            Console.WriteLine("  Every command is commented out; nothing was executed.");
            log("Index maintenance preview generated for " + database + "; entries=" + t.Rows.Count);
        }

        private static void BackupHistory(SqlConnection c, string database, Action<string> log)
        {
            Ui.Section("BACKUP HISTORY");
            string sql = "SELECT TOP 50 b.backup_start_date, b.backup_finish_date, b.type, " +
                "b.backup_size / 1048576.0 AS SizeMB, b.first_lsn, b.last_lsn, " +
                "m.physical_device_name FROM msdb..backupset b LEFT JOIN msdb..backupmediafamily m " +
                "ON b.media_set_id=m.media_set_id WHERE b.database_name=N'" + Lit(database) +
                "' ORDER BY b.backup_start_date DESC";
            DataTable t = Query(c, sql);
            Console.WriteLine("  {0,-20} {1,-8} {2,10} {3}", "START", "TYPE", "SIZE MB", "DEVICE");
            for (int i = 0; i < t.Rows.Count; i++)
            {
                DataRow r = t.Rows[i];
                string type = Convert.ToString(r["type"]);
                string label = type == "D" ? "FULL" : (type == "I" ? "DIFF" : (type == "L" ? "LOG" : type));
                Console.WriteLine("  {0,-20} {1,-8} {2,10:N1} {3}",
                    Convert.ToDateTime(r["backup_start_date"]).ToString("yyyy-MM-dd HH:mm"),
                    label, Convert.ToDouble(r["SizeMB"]), Convert.ToString(r["physical_device_name"]));
            }
            if (t.Rows.Count == 0) Console.WriteLine("  No backup history rows found in msdb.");
            Console.WriteLine("  LSN columns are available in msdb for manual chain review; this is not a restoreability guarantee.");
            log("Backup history inspected for " + database + "; rows=" + t.Rows.Count);
        }

        private static void GenerateRestoreScript(SqlConnection c, string database, string folder, Action<string> log)
        {
            string path = Ui.ReadRequired("Full backup file path on SQL Server host");
            if (path.IndexOf("'") >= 0 || path.IndexOf("\r") >= 0 || path.IndexOf("\n") >= 0)
                throw new ApplicationException("The path cannot contain apostrophes or line breaks.");
            StringBuilder b = new StringBuilder();
            b.AppendLine("-- PREVIEW ONLY. Verify backup chain and logical file names before execution.");
            b.AppendLine("-- Restore order: FULL, optional DIFFERENTIAL, then LOG backups in LSN order.");
            b.AppendLine("-- Replace paths and add MOVE clauses as required. No command is executed.");
            b.AppendLine("RESTORE HEADERONLY FROM DISK = N'" + path + "';");
            b.AppendLine("RESTORE FILELISTONLY FROM DISK = N'" + path + "';");
            b.AppendLine("-- RESTORE DATABASE " + Q(database) + " FROM DISK = N'" + path + "' WITH NORECOVERY;");
            b.AppendLine("-- RESTORE LOG " + Q(database) + " FROM DISK = N'<next-log-backup.bak>' WITH NORECOVERY;");
            b.AppendLine("-- RESTORE DATABASE " + Q(database) + " WITH RECOVERY;");
            string output = Path.Combine(folder, "Restore-Plan-" + Safe(database) + "-" +
                DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".sql");
            Write(output, b.ToString());
            Ui.Success("Restore plan template exported: " + output);
            Console.WriteLine("  This is a template, not a validated restore sequence.");
            log("Restore plan template generated for " + database);
        }

        private static void ShowSessions(SqlConnection c, Action<string> log)
        {
            Ui.Section("ACTIVE SESSIONS / BLOCKING");
            DataTable t = Query(c, "EXEC master..sp_who2");
            for (int i = 0; i < t.Rows.Count; i++)
            {
                string line = Row(t.Rows[i]);
                if (line.IndexOf("SUSP", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    line.IndexOf("BLOCK", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    line.IndexOf("RUNNABLE", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    line.IndexOf("SPID", StringComparison.OrdinalIgnoreCase) >= 0)
                    Console.WriteLine("  " + line);
            }
            Console.WriteLine("  Snapshot only. Do not KILL sessions without confirming ownership and impact.");
            log("Active session/blocking snapshot captured; rows=" + t.Rows.Count);
        }

        private static void ShowAgentJobs(SqlConnection c, Action<string> log)
        {
            Ui.Section("SQL AGENT JOBS");
            string sql = "SELECT j.name, j.enabled, h.run_date, h.run_time, h.run_status, h.message " +
                "FROM msdb..sysjobs j LEFT JOIN msdb..sysjobhistory h ON j.job_id=h.job_id AND h.step_id=0 " +
                "WHERE h.instance_id IS NULL OR h.instance_id=(SELECT MAX(h2.instance_id) FROM msdb..sysjobhistory h2 " +
                "WHERE h2.job_id=j.job_id AND h2.step_id=0) ORDER BY j.name";
            DataTable t = Query(c, sql);
            for (int i = 0; i < t.Rows.Count; i++)
            {
                DataRow r = t.Rows[i];
                string status = r["run_status"] == DBNull.Value ? "NO HISTORY" :
                    (Convert.ToInt32(r["run_status"]) == 1 ? "SUCCESS" :
                    (Convert.ToInt32(r["run_status"]) == 0 ? "FAILED" : "OTHER"));
                Console.WriteLine("  {0,-40} Enabled={1} Last={2}",
                    Clip(Convert.ToString(r["name"]), 40), Convert.ToString(r["enabled"]), status);
                if (status == "FAILED" && r["message"] != DBNull.Value)
                    Console.WriteLine("    " + Convert.ToString(r["message"]));
            }
            log("SQL Agent job status inspected; jobs=" + t.Rows.Count);
        }

        private static void ShowLogSpace(SqlConnection c, Action<string> log)
        {
            Ui.Section("TRANSACTION LOG USAGE");
            DataTable t = Query(c, "DBCC SQLPERF(LOGSPACE)");
            for (int i = 0; i < t.Rows.Count; i++)
                Console.WriteLine("  {0,-28} SizeMB={1,12:N1} Used={2,7:N2}%",
                    Convert.ToString(t.Rows[i][0]), Convert.ToDouble(t.Rows[i][1]),
                    Convert.ToDouble(t.Rows[i][2]));
            log("Transaction log usage snapshot captured; databases=" + t.Rows.Count);
        }

        private static void ShowGrowth(SqlConnection c, Action<string> log)
        {
            Ui.Section("DATABASE / FILE GROWTH INVENTORY");
            DataTable t = Query(c, "SELECT d.name, a.name AS LogicalName, a.filename, a.size, a.growth, a.status " +
                "FROM master..sysdatabases d JOIN master..sysaltfiles a ON d.dbid=a.dbid ORDER BY d.name,a.fileid");
            Console.WriteLine("  {0,-22} {1,-18} {2,10} {3,10} {4}", "DATABASE", "FILE", "SIZE MB", "GROWTH", "PATH");
            for (int i = 0; i < t.Rows.Count; i++)
            {
                DataRow r = t.Rows[i];
                string line = String.Format("{0,-22} {1,-18} {2,10:N1} {3,10} {4}",
                    Clip(Convert.ToString(r["name"]), 22), Clip(Convert.ToString(r["LogicalName"]), 18),
                    Convert.ToDouble(r["size"]) * 8.0 / 1024.0, Convert.ToString(r["growth"]),
                    Convert.ToString(r["filename"]));
                Console.WriteLine("  " + line);
                log("GROWTH INVENTORY: " + line);
            }
            log("Database/file growth inventory captured; files=" + t.Rows.Count);
        }

        private static void RunDbcc(SqlConnection c, string sql, Action<string> log)
        {
            SqlInfoMessageEventHandler h = delegate(object sender, SqlInfoMessageEventArgs e)
            {
                foreach (SqlError error in e.Errors)
                {
                    Console.WriteLine("  " + error.Message);
                    log("DBCC: " + error.Message);
                }
            };
            c.InfoMessage += h;
            try
            {
                using (SqlCommand cmd = c.CreateCommand())
                {
                    cmd.CommandText = sql; cmd.CommandTimeout = 0;
                    using (SqlDataReader r = cmd.ExecuteReader())
                    {
                        do { while (r.Read()) Console.WriteLine("  " + Row(r)); } while (r.NextResult());
                    }
                }
            }
            finally { c.InfoMessage -= h; }
            log("DBCC completed: " + sql);
        }

        private static DataTable Query(SqlConnection c, string sql)
        {
            DataTable t = new DataTable();
            using (SqlCommand cmd = c.CreateCommand())
            {
                cmd.CommandText = sql; cmd.CommandTimeout = 0;
                using (SqlDataAdapter a = new SqlDataAdapter(cmd)) a.Fill(t);
            }
            return t;
        }
        private static string Row(IDataRecord r)
        {
            StringBuilder b = new StringBuilder();
            for (int i = 0; i < r.FieldCount; i++)
            {
                if (i > 0) b.Append(" | ");
                if (!r.IsDBNull(i)) b.Append(Convert.ToString(r.GetValue(i)));
            }
            return b.ToString();
        }
        private static string Row(DataRow r)
        {
            StringBuilder b = new StringBuilder();
            for (int i = 0; i < r.Table.Columns.Count; i++)
            {
                if (i > 0) b.Append(" | ");
                if (!r.IsNull(i)) b.Append(Convert.ToString(r[i]));
            }
            return b.ToString();
        }
        private static string Q(string s) { return "[" + s.Replace("]", "]]") + "]"; }
        private static string Lit(string s) { return s.Replace("'", "''"); }
        private static string Safe(string s) { return s.Replace(Path.DirectorySeparatorChar, '_').Replace(':', '_').Replace(' ', '_'); }
        private static string Clip(string s, int n) { return s.Length <= n ? s : s.Substring(0, n - 3) + "..."; }
        private static void Write(string path, string content)
        {
            using (StreamWriter w = new StreamWriter(path, false, new UTF8Encoding(false))) w.Write(content);
        }
    }
}
