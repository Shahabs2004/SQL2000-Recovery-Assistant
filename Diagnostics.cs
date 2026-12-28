using System;
using System.Data;
using System.Data.SqlClient;
using System.IO;
using System.Text;

namespace SQL2000RecoveryAssistant
{
    // Read-only operational diagnostics. All queries use SQL Server 2000 catalogs.
    internal sealed class Diagnostics
    {
        public static void RunMenu(SqlConnection c, string baseDirectory, Action<string> log)
        {
            while (true)
            {
                Console.WriteLine();
                Ui.Section("DIAGNOSTICS & REPORTING");
                Ui.MenuItem("1", "Server and database health overview");
                Ui.MenuItem("2", "Inspect SQL Server ERRORLOG");
                Ui.MenuItem("3", "Report orphaned database users");
                Ui.MenuItem("4", "Generate HTML health report");
                Ui.MenuItem("5", "Inspect database files and paths");
                Ui.MenuItem("6", "SQL Server 2000 recovery decision guide");
                Ui.MenuItem("7", "Read-only index / fragmentation inspection");
                Ui.MenuItem("8", "Export inventory as CSV");
                Ui.MenuItem("9", "Analyze recent recovery / CHECKDB log");
                Ui.MenuItem("10", "Verify a backup file (RESTORE VERIFYONLY)");
                Ui.MenuItem("11", "Map an orphaned user to an existing login");
                Ui.MenuItem("12", "Database compatibility-level inventory");
                Ui.MenuItem("0", "Return to main menu");
                string choice = Ui.ReadChoice();
                try
                {
                    if (choice == "0") return;
                    if (choice == "1") ShowOverview(c, log);
                    else if (choice == "2") ShowErrorLog(c, log);
                    else if (choice == "3") ShowOrphanedUsers(c, log);
                    else if (choice == "4") ExportHtmlReport(c, baseDirectory, log);
                    else if (choice == "5") ShowFileInventory(c, log);
                    else if (choice == "6") ShowRecoveryGuide(c, log);
                    else if (choice == "7") ShowIndexInspection(c, log);
                    else if (choice == "8") ExportCsvReport(c, baseDirectory, log);
                    else if (choice == "9") AnalyzeRecentLog(baseDirectory, log);
                    else if (choice == "10") VerifyBackup(c, log);
                    else if (choice == "11") MapOrphanedUser(c, log);
                    else if (choice == "12") ShowCompatibilityLevels(c, log);
                    else Ui.Warning("Invalid selection.");
                    Ui.Pause();
                }
                catch (Exception ex)
                {
                    Ui.Error("Diagnostic failed: " + ex.Message);
                    log("DIAGNOSTIC ERROR: " + ex.ToString());
                    Ui.Pause();
                }
            }
        }

        private static DataTable GetInventory(SqlConnection c)
        {
            DataTable t = new DataTable();
            string sql = "SELECT d.name, d.status, " +
                "DATABASEPROPERTYEX(d.name,'Status') AS DbStatus, " +
                "DATABASEPROPERTYEX(d.name,'UserAccess') AS UserAccess, " +
                "COUNT(a.fileid) AS FileCount, SUM(a.size) * 8.0 / 1024 AS SizeMB " +
                "FROM master..sysdatabases d LEFT JOIN master..sysaltfiles a ON d.dbid=a.dbid " +
                "GROUP BY d.name, d.status ORDER BY d.name";
            using (SqlCommand cmd = c.CreateCommand())
            {
                cmd.CommandText = sql; cmd.CommandTimeout = 0;
                using (SqlDataAdapter a = new SqlDataAdapter(cmd)) a.Fill(t);
            }
            return t;
        }

        private static void ShowOverview(SqlConnection c, Action<string> log)
        {
            string server = Convert.ToString(Scalar(c, "SELECT @@SERVERNAME"));
            string version = Convert.ToString(Scalar(c, "SELECT @@VERSION"));
            Ui.Section("SERVER OVERVIEW");
            Console.WriteLine("  Server       : " + server);
            Console.WriteLine("  Current time : " + Convert.ToString(Scalar(c, "SELECT GETDATE()")));
            Console.WriteLine("  Version      : " + FirstLine(version));
            Console.WriteLine();
            Ui.Section("DATABASE INVENTORY");
            DataTable t = GetInventory(c);
            Console.WriteLine("  {0,-28} {1,-12} {2,-12} {3,8} {4,12}", "DATABASE", "STATUS", "ACCESS", "FILES", "SIZE (MB)");
            Console.WriteLine("  " + new String('-', 76));
            for (int i = 0; i < t.Rows.Count; i++)
            {
                DataRow r = t.Rows[i];
                ConsoleColor old = Console.ForegroundColor;
                string status = Convert.ToString(r["DbStatus"]);
                if (!String.Equals(status, "ONLINE", StringComparison.OrdinalIgnoreCase)) Console.ForegroundColor = ConsoleColor.Yellow;
                Console.WriteLine("  {0,-28} {1,-12} {2,-12} {3,8} {4,12:N1}",
                    Clip(Convert.ToString(r["name"]), 28), Clip(status, 12),
                    Clip(Convert.ToString(r["UserAccess"]), 12),
                    Convert.ToInt32(r["FileCount"]), r["SizeMB"] == DBNull.Value ? 0 : Convert.ToDouble(r["SizeMB"]));
                Console.ForegroundColor = old;
            }
            Console.WriteLine();
            Console.WriteLine("  Databases found: " + t.Rows.Count);
            log("Server inventory viewed; database count=" + t.Rows.Count);
        }

        private static void ShowErrorLog(SqlConnection c, Action<string> log)
        {
            Ui.Section("SQL SERVER ERRORLOG");
            Console.WriteLine("  Reading the active SQL Server ERRORLOG using xp_readerrorlog...");
            DataTable t = new DataTable();
            using (SqlCommand cmd = c.CreateCommand())
            {
                cmd.CommandText = "EXEC master..xp_readerrorlog";
                cmd.CommandTimeout = 60;
                using (SqlDataAdapter a = new SqlDataAdapter(cmd)) a.Fill(t);
            }
            int shown = 0;
            for (int i = t.Rows.Count - 1; i >= 0 && shown < 100; i--)
            {
                string line = RowText(t.Rows[i]);
                if (ContainsAny(line, new string[] { "error", "suspect", "823", "824", "825", "recovery", "I/O", "corrupt", "failed" }))
                {
                    Console.WriteLine("  " + line);
                    shown++;
                }
            }
            if (shown == 0) Console.WriteLine("  No matching warning/error terms found in the active log.");
            Console.WriteLine("  Matching entries displayed: " + shown + " (maximum 100).");
            log("ERRORLOG inspected; matching rows displayed=" + shown);
        }

        private static void ShowOrphanedUsers(SqlConnection c, Action<string> log)
        {
            string db = Ui.ReadRequired("Database name to inspect");
            Ui.Section("ORPHANED USER REPORT");
            Console.WriteLine("  Running the SQL Server 2000 read-only Report mode.");
            SqlCommand cmd = c.CreateCommand();
            cmd.CommandText = "USE " + Q(db) + "; EXEC sp_change_users_login 'Report'";
            cmd.CommandTimeout = 0;
            int count = 0;
            using (SqlDataReader reader = cmd.ExecuteReader())
            {
                do
                {
                    while (reader.Read())
                    {
                        StringBuilder b = new StringBuilder();
                        for (int i = 0; i < reader.FieldCount; i++)
                        {
                            if (i > 0) b.Append(" | ");
                            if (!reader.IsDBNull(i)) b.Append(Convert.ToString(reader.GetValue(i)));
                        }
                        Console.WriteLine("  " + b.ToString());
                        count++;
                    }
                } while (reader.NextResult());
            }
            if (count == 0) Console.WriteLine("  No orphaned users were returned (or the server returned no rows).");
            Console.WriteLine("  This report does not change users or passwords.");
            log("Orphaned user report completed for " + db + "; rows=" + count);
        }

        private static void ExportHtmlReport(SqlConnection c, string baseDirectory, Action<string> log)
        {
            DataTable t = GetInventory(c);
            string server = Convert.ToString(Scalar(c, "SELECT @@SERVERNAME"));
            string version = Convert.ToString(Scalar(c, "SELECT @@VERSION"));
            StringBuilder h = new StringBuilder();
            h.AppendLine("<!DOCTYPE html><html><head><meta charset='utf-8'><title>SQL2000 Health Report</title>");
            h.AppendLine("<style>body{font:14px Segoe UI,Arial;background:#f3f5f8;color:#202938;margin:32px}main{max-width:1100px;margin:auto;background:#fff;padding:28px;border:1px solid #dce2ea;border-radius:10px}h1{margin-top:0;color:#17365d}table{border-collapse:collapse;width:100%;margin-top:18px}th,td{padding:10px;border-bottom:1px solid #e5e9ef;text-align:left}th{background:#edf2f8}.warn{color:#9b4b00;font-weight:bold}.meta{color:#526174}</style></head><body><main>");
            h.AppendLine("<h1>SQL Server Health Report</h1>");
            h.AppendLine("<p class='meta'>Generated " + Html(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")) + "</p>");
            h.AppendLine("<p><b>Server:</b> " + Html(server) + "</p><p><b>Version:</b> " + Html(FirstLine(version)) + "</p>");
            h.AppendLine("<h2>Database inventory</h2><table><tr><th>Database</th><th>Status</th><th>Access</th><th>Files</th><th>Size (MB)</th><th>Status bits</th></tr>");
            for (int i = 0; i < t.Rows.Count; i++)
            {
                DataRow r = t.Rows[i];
                string status = Convert.ToString(r["DbStatus"]);
                h.Append("<tr><td>" + Html(Convert.ToString(r["name"])) + "</td><td class='" +
                    (String.Equals(status, "ONLINE", StringComparison.OrdinalIgnoreCase) ? "" : "warn") + "'>" +
                    Html(status) + "</td><td>" + Html(Convert.ToString(r["UserAccess"])) + "</td><td>" +
                    Html(Convert.ToString(r["FileCount"])) + "</td><td>" +
                    (r["SizeMB"] == DBNull.Value ? "0" : Convert.ToDouble(r["SizeMB"]).ToString("N1")) +
                    "</td><td>" + Html(Convert.ToString(r["status"])) + "</td></tr>");
            }
            h.AppendLine("</table><p class='meta'>This report is informational. It does not run CHECKDB and does not certify database integrity.</p></main></body></html>");
            string path = Path.Combine(baseDirectory, "SQL2000-Health-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".html");
            using (StreamWriter w = new StreamWriter(path, false, new UTF8Encoding(false))) w.Write(h.ToString());
            Ui.Success("HTML report saved: " + path);
            log("HTML health report exported to " + path);
        }

        private static void ShowFileInventory(SqlConnection c, Action<string> log)
        {
            string db = Ui.ReadRequired("Database name");
            DataTable t = new DataTable();
            using (SqlCommand cmd = c.CreateCommand())
            {
                cmd.CommandText = "SELECT name, filename, fileid, size, status FROM master..sysaltfiles WHERE dbid=DB_ID(N'" + Lit(db) + "') ORDER BY fileid";
                cmd.CommandTimeout = 0;
                using (SqlDataAdapter a = new SqlDataAdapter(cmd)) a.Fill(t);
            }
            Ui.Section("DATABASE FILE INVENTORY: " + db);
            Console.WriteLine("  {0,-20} {1,-6} {2,12} {3}", "LOGICAL NAME", "ID", "SIZE (MB)", "PHYSICAL PATH");
            Console.WriteLine("  " + new String('-', 100));
            for (int i = 0; i < t.Rows.Count; i++)
            {
                DataRow r = t.Rows[i];
                double mb = Convert.ToDouble(r["size"]) * 8.0 / 1024.0;
                Console.WriteLine("  {0,-20} {1,-6} {2,12:N1} {3}",
                    Clip(Convert.ToString(r["name"]), 20), r["fileid"], mb, r["filename"]);
            }
            Console.WriteLine();
            Console.WriteLine("  Stop SQL Server before copying MDF/NDF/LDF files.");
            Console.WriteLine("  Preserve original files unchanged and copy to separate storage.");
            log("File inventory inspected for " + db + "; files=" + t.Rows.Count);
        }

        private static void ShowRecoveryGuide(SqlConnection c, Action<string> log)
        {
            string db = Ui.ReadRequired("Database name");
            object statusValue = Scalar(c, "SELECT DATABASEPROPERTYEX(N'" + Lit(db) + "','Status')");
            string status = Convert.ToString(statusValue);
            object bitsValue = Scalar(c, "SELECT status FROM master..sysdatabases WHERE name=N'" + Lit(db) + "'");
            int bits = Convert.ToInt32(bitsValue);
            Ui.Section("RECOVERY DECISION GUIDE");
            Console.WriteLine("  Database: " + db);
            Console.WriteLine("  Engine status: " + status);
            Console.WriteLine("  Legacy status bitmask: " + bits);
            if ((bits & 256) == 256 || String.Equals(status, "SUSPECT", StringComparison.OrdinalIgnoreCase))
            {
                Ui.Error("SUSPECT: do not clear catalog bits or repeatedly restart the service.");
                Console.WriteLine("  1. Preserve offline copies of every MDF/NDF/LDF file.");
                Console.WriteLine("  2. Read ERRORLOG and identify the first recovery failure.");
                Console.WriteLine("  3. Check storage, permissions, disk space and file availability.");
                Console.WriteLine("  4. Run guided CHECKDB repair only after accepting potential data loss.");
                Console.WriteLine("  SQL Server 2000 has no supported EMERGENCY database state.");
            }
            else if (String.Equals(status, "RECOVERY_PENDING", StringComparison.OrdinalIgnoreCase))
            {
                Ui.Warning("RECOVERY_PENDING: SQL Server cannot start database recovery.");
                Console.WriteLine("  Check file paths, storage health, disk space and SQL Server service-account permissions.");
                Console.WriteLine("  Inspect ERRORLOG before attempting repair.");
            }
            else if (String.Equals(status, "RECOVERING", StringComparison.OrdinalIgnoreCase) ||
                     String.Equals(status, "RESTORING", StringComparison.OrdinalIgnoreCase))
            {
                Ui.Warning("Recovery/restore is in progress or awaiting a restore sequence.");
                Console.WriteLine("  Do not interrupt recovery or bring the database online prematurely.");
                Console.WriteLine("  Review restore history and ERRORLOG.");
            }
            else if (String.Equals(status, "OFFLINE", StringComparison.OrdinalIgnoreCase))
            {
                Ui.Warning("OFFLINE: confirm whether the database was intentionally taken offline.");
                Console.WriteLine("  Verify maintenance records and file availability before bringing it online.");
            }
            else if (String.Equals(status, "ONLINE", StringComparison.OrdinalIgnoreCase))
            {
                Ui.Success("ONLINE: start with read-only DBCC CHECKDB and a verified full backup.");
                Console.WriteLine("  Validate application-level data after any repair.");
            }
            else
            {
                Ui.Warning("Status is not classified. Preserve files and inspect ERRORLOG before action.");
            }
            log("Recovery decision guide displayed for " + db + "; status=" + status + "; bits=" + bits);
        }

        private static void ShowIndexInspection(SqlConnection c, Action<string> log)
        {
            string db = Ui.ReadRequired("Database name");
            Ui.Section("READ-ONLY INDEX INSPECTION");
            Console.WriteLine("  DBCC SHOWCONTIG reports physical index layout; it does not repair corruption.");
            using (SqlCommand cmd = c.CreateCommand())
            {
                cmd.CommandText = "USE " + Q(db) + "; DBCC SHOWCONTIG WITH TABLERESULTS, ALL_INDEXES";
                cmd.CommandTimeout = 0;
                using (SqlDataReader reader = cmd.ExecuteReader())
                {
                    do
                    {
                        while (reader.Read())
                        {
                            StringBuilder row = new StringBuilder();
                            for (int i = 0; i < reader.FieldCount; i++)
                            {
                                if (i > 0) row.Append(" | ");
                                if (!reader.IsDBNull(i)) row.Append(Convert.ToString(reader.GetValue(i)));
                            }
                            if (row.Length > 0) Console.WriteLine("  " + row.ToString());
                        }
                    } while (reader.NextResult());
                }
            }
            log("DBCC SHOWCONTIG completed for " + db);
        }

        private static void ExportCsvReport(SqlConnection c, string baseDirectory, Action<string> log)
        {
            DataTable t = GetInventory(c);
            string path = Path.Combine(baseDirectory, "SQL2000-Inventory-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".csv");
            using (StreamWriter w = new StreamWriter(path, false, new UTF8Encoding(true)))
            {
                w.WriteLine("Database,Status,UserAccess,FileCount,SizeMB,StatusBits");
                for (int i = 0; i < t.Rows.Count; i++)
                {
                    DataRow r = t.Rows[i];
                    w.WriteLine(Csv(Convert.ToString(r["name"])) + "," +
                        Csv(Convert.ToString(r["DbStatus"])) + "," +
                        Csv(Convert.ToString(r["UserAccess"])) + "," +
                        Csv(Convert.ToString(r["FileCount"])) + "," +
                        Csv(r["SizeMB"] == DBNull.Value ? "0" : Convert.ToDouble(r["SizeMB"]).ToString("0.0")) + "," +
                        Csv(Convert.ToString(r["status"])));
                }
            }
            Ui.Success("CSV inventory exported: " + path);
            log("CSV inventory exported to " + path);
        }


        private static void VerifyBackup(SqlConnection c, Action<string> log)
        {
            string path = Ui.ReadRequired("Backup file path on SQL Server host");
            if (path.IndexOf("'") >= 0) throw new ApplicationException("Apostrophes are not allowed in backup paths.");
            Ui.Section("BACKUP MEDIA VERIFICATION");
            Console.WriteLine("  RESTORE VERIFYONLY reads the backup media; it does not restore a database.");
            Console.WriteLine("  It is not a substitute for a test restore.");
            using (SqlCommand cmd = c.CreateCommand())
            {
                cmd.CommandText = "RESTORE VERIFYONLY FROM DISK = N'" + Lit(path) + "'";
                cmd.CommandTimeout = 0;
                cmd.ExecuteNonQuery();
            }
            Ui.Success("SQL Server reported that the backup set is valid for VERIFYONLY.");
            log("RESTORE VERIFYONLY completed successfully for " + path);
        }

        private static void MapOrphanedUser(SqlConnection c, Action<string> log)
        {
            string db = Ui.ReadRequired("Database name");
            string user = Ui.ReadRequired("Orphaned database user name");
            string login = Ui.ReadRequired("Existing SQL Server login name");
            if (String.Equals(user, "dbo", StringComparison.OrdinalIgnoreCase) ||
                String.Equals(user, "guest", StringComparison.OrdinalIgnoreCase) ||
                String.Equals(user, "sys", StringComparison.OrdinalIgnoreCase))
                throw new ApplicationException("System database principals cannot be remapped by this helper.");

            object databaseId = Scalar(c, "SELECT DB_ID(N'" + Lit(db) + "')");
            if (databaseId == null || databaseId == DBNull.Value)
                throw new ApplicationException("Database was not found.");
            object loginCount = Scalar(c, "SELECT COUNT(*) FROM master..syslogins WHERE name=N'" + Lit(login) + "'");
            if (Convert.ToInt32(loginCount) != 1)
                throw new ApplicationException("The specified SQL Server login does not exist uniquely. This helper does not create logins.");
            object userCount = Scalar(c, "SELECT COUNT(*) FROM " + Q(db) + "..sysusers WHERE name=N'" + Lit(user) + "'");
            if (Convert.ToInt32(userCount) != 1)
                throw new ApplicationException("The specified database user does not exist uniquely.");

            Ui.Section("ORPHANED USER MAPPING");
            Console.WriteLine("  Database user : " + user);
            Console.WriteLine("  Target login  : " + login);
            Console.WriteLine("  This changes the database user's SID mapping; it does not create a login or reset a password.");
            Console.Write("  Type exactly MAP " + user + " TO " + login + " to continue: ");
            if (Console.ReadLine() != "MAP " + user + " TO " + login)
            {
                Ui.Warning("Mapping cancelled.");
                return;
            }
            using (SqlCommand cmd = c.CreateCommand())
            {
                cmd.CommandText = "USE " + Q(db) + "; EXEC sp_change_users_login 'Update_One', '" +
                    Lit(user) + "', '" + Lit(login) + "'";
                cmd.CommandTimeout = 0;
                cmd.ExecuteNonQuery();
            }
            Ui.Success("User mapping procedure completed. Re-run the orphaned-user report to verify.");
            log("Mapped database user " + db + "." + user + " to existing login " + login);
        }

        private static void ShowCompatibilityLevels(SqlConnection c, Action<string> log)
        {
            Ui.Section("DATABASE COMPATIBILITY LEVELS");
            DataTable t = new DataTable();
            using (SqlCommand cmd = c.CreateCommand())
            {
                cmd.CommandText = "SELECT name, cmptlevel FROM master..sysdatabases ORDER BY name";
                cmd.CommandTimeout = 60;
                using (SqlDataAdapter a = new SqlDataAdapter(cmd)) a.Fill(t);
            }
            Console.WriteLine("  {0,-32} {1,-16} {2}", "DATABASE", "LEVEL", "INTERPRETATION");
            Console.WriteLine("  " + new String('-', 76));
            for (int i = 0; i < t.Rows.Count; i++)
            {
                int level = Convert.ToInt32(t.Rows[i]["cmptlevel"]);
                string description = level == 80 ? "SQL Server 2000" :
                    level == 70 ? "SQL Server 7.0" :
                    level == 65 ? "SQL Server 6.5" : "Legacy / engine-specific";
                Console.WriteLine("  {0,-32} {1,-16} {2}",
                    Clip(Convert.ToString(t.Rows[i]["name"]), 32), level, description);
            }
            Console.WriteLine();
            Console.WriteLine("  Compatibility level controls language behavior; it does not change the database file format.");
            log("Compatibility-level inventory displayed; databases=" + t.Rows.Count);
        }

        private static void AnalyzeRecentLog(string baseDirectory, Action<string> log)
        {
            string[] files = Directory.GetFiles(baseDirectory, "Recovery_*.log");
            if (files.Length == 0)
            {
                Ui.Warning("No Recovery_*.log file was found in the application folder.");
                return;
            }
            Array.Sort(files);
            string path = files[files.Length - 1];
            string[] lines = File.ReadAllLines(path);
            int consistency = 0, io = 0, index = 0, allocation = 0, suspect = 0;
            Ui.Section("RECOVERY LOG ANALYSIS");
            Console.WriteLine("  Log file: " + path);
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                bool relevant = false;
                if (ContainsAny(line, new string[] { "8951", "8955" })) { consistency++; relevant = true; }
                if (ContainsAny(line, new string[] { "823", "824", "825" })) { io++; relevant = true; }
                if (line.IndexOf("644", StringComparison.OrdinalIgnoreCase) >= 0) { index++; relevant = true; }
                if (line.IndexOf("allocation error", StringComparison.OrdinalIgnoreCase) >= 0) { allocation++; relevant = true; }
                if (line.IndexOf("SUSPECT", StringComparison.OrdinalIgnoreCase) >= 0) { suspect++; relevant = true; }
                if (relevant) Console.WriteLine("  " + line);
            }
            Console.WriteLine();
            Console.WriteLine("  Signal counts (a line may contribute to more than one category):");
            Console.WriteLine("    Consistency messages 8951/8955 : " + consistency);
            Console.WriteLine("    I/O messages 823/824/825       : " + io);
            Console.WriteLine("    Index entry messages 644       : " + index);
            Console.WriteLine("    Allocation-error mentions      : " + allocation);
            Console.WriteLine("    SUSPECT mentions                : " + suspect);
            Console.WriteLine();
            if (io > 0)
            {
                Ui.Error("Possible storage/I/O problem: investigate Windows System log, controller, disks and cabling before repair.");
            }
            if (consistency > 0 || index > 0 || allocation > 0)
            {
                Ui.Warning("Database consistency/index damage is indicated. Preserve offline file copies; run read-only CHECKDB and review its complete output.");
            }
            if (suspect > 0)
            {
                Ui.Warning("SUSPECT state detected in the log. Identify the first recovery failure, not just the final SUSPECT message.");
            }
            if (io == 0 && consistency == 0 && index == 0 && allocation == 0 && suspect == 0)
            {
                Console.WriteLine("  No recognized corruption/I/O signatures found in this log.");
            }
            Console.WriteLine();
            Console.WriteLine("  This is a heuristic text scan, not a DBCC parser or proof of database health.");
            Console.WriteLine("  Never run REPAIR_ALLOW_DATA_LOSS solely because this analyzer found a keyword.");
            log("Analyzed recovery log " + path + "; 895x=" + consistency + "; I/O=" + io + "; 644=" + index);
        }

        private static string Csv(string value)
        {
            return "\"" + (value == null ? "" : value.Replace("\"", "\"\"")) + "\"";
        }
        private static string Lit(string value) { return value.Replace("'", "''"); }

        private static object Scalar(SqlConnection c, string sql)
        {
            using (SqlCommand cmd = c.CreateCommand()) { cmd.CommandText = sql; cmd.CommandTimeout = 0; return cmd.ExecuteScalar(); }
        }
        private static string RowText(DataRow r)
        {
            StringBuilder b = new StringBuilder();
            for (int i = 0; i < r.Table.Columns.Count; i++)
            {
                if (i > 0) b.Append(" | ");
                if (!r.IsNull(i)) b.Append(Convert.ToString(r[i]));
            }
            return b.ToString();
        }
        private static bool ContainsAny(string value, string[] terms)
        {
            for (int i = 0; i < terms.Length; i++)
                if (value.IndexOf(terms[i], StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }
        private static string FirstLine(string value)
        {
            if (value == null) return "";
            int i = value.IndexOfAny(new char[] { '\r', '\n' });
            return i < 0 ? value : value.Substring(0, i);
        }
        private static string Clip(string value, int length)
        { return value.Length <= length ? value : value.Substring(0, length - 3) + "..."; }
        private static string Html(string value)
        {
            if (value == null) return "";
            return value.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;").Replace("'", "&#39;");
        }
        private static string Q(string value) { return "[" + value.Replace("]", "]]") + "]"; }
    }
}
