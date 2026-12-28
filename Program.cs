using System;
using System.Data;
using System.Data.SqlClient;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace SQL2000RecoveryAssistant
{
    internal sealed class Program
    {
        private static string _logPath;
        private static string _auditPath;
        private static int _auditSequence;

        private static void Main(string[] args)
        {
            Console.Title = "SQL2000 Recovery Assistant | Legacy Database Recovery";
            try { Console.WindowWidth = 100; Console.BufferWidth = 100; } catch { }
            _logPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "Recovery_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".log");
            _auditPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "Audit_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".log");
            _auditSequence = 0;

            WriteLog("SQL2000 Recovery Assistant started.");
            ShowIntro();

            SqlConnection connection = null;
            try
            {
                string server = ReadRequired("SQL Server name or IP");
                string user = ReadRequired("SQL Login");
                string password = ReadPassword("SQL Password");

                SqlConnectionStringBuilder builder = new SqlConnectionStringBuilder();
                builder.DataSource = server;
                builder.InitialCatalog = "master";
                builder.UserID = user;
                builder.Password = password;
                builder.ConnectTimeout = 15;
                builder.ApplicationName = "SQL2000RecoveryAssistant";

                connection = new SqlConnection(builder.ConnectionString);
                WriteLog("Connecting to " + server + "...");
                connection.Open();

                string version = Convert.ToString(ExecuteScalar(connection, "SELECT @@VERSION"));
                Console.WriteLine();
                Console.WriteLine(version);
                WriteLog("Connected. SQL version: " + version.Replace(Environment.NewLine, " "));

                if (version.IndexOf("Microsoft SQL Server", StringComparison.OrdinalIgnoreCase) < 0)
                    throw new ApplicationException("Could not identify the SQL Server version.");

                string database = ReadRequired("Database name");
                DatabaseInfo info = GetDatabaseInfo(connection, database);
                DisplayDatabase(info);

                if (info.IsSuspect)
                {
                    WriteLog("Database is marked SUSPECT. No status bits or files were modified.");
                    ShowSuspectGuidance(info);
                }
                RunMenu(connection, info);
            }
            catch (Exception ex)
            {
                WriteLog("FATAL: " + ex.ToString());
                Console.WriteLine();
                Console.ForegroundColor = ConsoleColor.Red;
                Console.WriteLine("ERROR: " + ex.Message);
                Console.ResetColor();
            }
            finally
            {
                if (connection != null)
                {
                    if (connection.State != ConnectionState.Closed) connection.Close();
                    connection.Dispose();
                }
                Console.WriteLine();
                Console.WriteLine("Operation log : " + _logPath);
                Console.WriteLine("Audit trail   : " + _auditPath);
                Console.WriteLine("Press ENTER to exit.");
                Console.ReadLine();
            }
        }


        private static void ShowIntro()
        {
            Ui.Header("VERSION 3.0 | OPERATIONS CONSOLE", "SQL Server 2000 diagnostics, maintenance and recovery");
            Console.WriteLine("  PROGRAM BY SHAHAB SADEGHI");
            Console.WriteLine("  SQL Server 2000  |  C# 2.0  |  .NET Framework 2.0");
            Console.WriteLine("  Read-only diagnostics first. Destructive actions require explicit confirmation.");
            Console.WriteLine();
            Ui.Warning("Before repair: preserve offline copies of every database file.");
            Console.WriteLine();
        }

        private static void RunMenu(SqlConnection connection, DatabaseInfo info)
        {
            while (true)
            {
                Ui.Header("Main dashboard", "Choose an operation. Type 0 at any menu to return or exit.");
                Ui.Dashboard(Convert.ToString(ExecuteScalar(connection, "SELECT @@SERVERNAME")),
                    info.Name, info.DatabaseStatus, info.UserAccess);
                Ui.Section("DATABASE OPERATIONS");
                Ui.MenuItem("1", "Refresh database status and file inventory");
                Ui.MenuItem("2", "Create full database backup");
                Ui.MenuItem("3", "Run read-only DBCC CHECKDB");
                Ui.MenuItem("4", "Repair with REPAIR_ALLOW_DATA_LOSS  [DESTRUCTIVE]");
                Ui.Section("TOOLS");
                Ui.MenuItem("5", "Export SQL Server 2000 maintenance scripts");
                Ui.MenuItem("6", "Interactive database maintenance");
                Ui.MenuItem("7", "SUSPECT diagnosis and guided recovery");
                Ui.MenuItem("8", "Diagnostics, ERRORLOG and health reports");
                Ui.MenuItem("9", "Recovery preflight (files, state and drive space)");
                Ui.MenuItem("10", "CHECKDB intelligence and corruption triage");
                Ui.MenuItem("11", "Extended administration and monitoring");
                Ui.Section("SESSION");
                Ui.MenuItem("0", "Exit application");
                Console.WriteLine();
                Ui.Info("Logs are saved beside the application executable.");
                string choice = Ui.ReadChoice();

                if (choice == "0") return;
                try
                {
                    if (choice == "1")
                    {
                        info = GetDatabaseInfo(connection, info.Name);
                        DisplayDatabase(info);
                        Pause();
                    }
                    else if (choice == "2")
                    {
                        info = GetDatabaseInfo(connection, info.Name);
                        if (IsOnline(info)) BackupDatabase(connection, info);
                        Pause();
                    }
                    else if (choice == "3")
                    {
                        info = GetDatabaseInfo(connection, info.Name);
                        if (IsOnline(info)) RunCheckDb(connection, info.Name, false);
                        Pause();
                    }
                    else if (choice == "4")
                    {
                        info = GetDatabaseInfo(connection, info.Name);
                        if (IsOnline(info)) DestructiveRepair(connection, info);
                        Pause();
                    }
                    else if (choice == "5")
                    {
                        string folder = MaintenanceScripts.ExportAll(AppDomain.CurrentDomain.BaseDirectory);
                        WriteLog("Exported maintenance script library to " + folder);
                        Ui.Success("Maintenance scripts exported to: " + folder);
                        Console.WriteLine("Review each .sql file before execution. Destructive scripts default to preview/commented mode.");
                        Pause();
                    }
                    else if (choice == "6")
                    {
                        MaintenanceActions.RunMenu(connection, info.Name, delegate(string message) { WriteLog(message); });
                        info = GetDatabaseInfo(connection, info.Name);
                        DisplayDatabase(info);
                    }
                    else if (choice == "7")
                    {
                        SuspectRecovery.RunMenu(connection, info.Name, delegate(string message) { WriteLog(message); });
                        info = GetDatabaseInfo(connection, info.Name);
                        DisplayDatabase(info);
                    }
                    else if (choice == "8")
                    {
                        Diagnostics.RunMenu(connection, AppDomain.CurrentDomain.BaseDirectory,
                            delegate(string message) { WriteLog(message); });
                    }
                    else if (choice == "9")
                    {
                        OperationsSafety.RunPreflight(connection, info.Name, delegate(string message) { WriteLog(message); });
                        Pause();
                    }
                    else if (choice == "10")
                    {
                        OperationsSafety.RunCheckDbAnalysis(connection, info.Name, delegate(string message) { WriteLog(message); });
                        Pause();
                    }
                    else if (choice == "11")
                    {
                        ExtendedToolkit.RunMenu(connection, info.Name, AppDomain.CurrentDomain.BaseDirectory, delegate(string message) { WriteLog(message); });
                    }
                    else
                    {
                        Ui.Warning("Invalid selection.");
                        Pause();
                    }
                }
                catch (Exception ex)
                {
                    WriteLog("MENU OPERATION ERROR: " + ex.ToString());
                    Ui.Error(ex.Message);
                    Pause();
                }
            }
        }

        private static void Pause()
        {
            Console.WriteLine();
            Console.Write("  Press ENTER to continue...");
            Console.ReadLine();
        }

        private static DatabaseInfo GetDatabaseInfo(SqlConnection connection, string name)
        {
            DatabaseInfo info = new DatabaseInfo();
            using (SqlCommand command = connection.CreateCommand())
            {
                command.CommandText = "SELECT name, status FROM master..sysdatabases WHERE name = @name";
                command.Parameters.Add("@name", SqlDbType.VarChar, 128).Value = name;
                using (SqlDataReader reader = command.ExecuteReader())
                {
                    if (!reader.Read()) throw new ApplicationException("Database '" + name + "' was not found.");
                    info.Name = Convert.ToString(reader["name"]);
                    info.Status = Convert.ToInt32(reader["status"]);
                }
            }

            info.IsSuspect = (info.Status & 256) == 256;
            info.Files = new DataTable();
            using (SqlCommand command = connection.CreateCommand())
            {
                command.CommandText =
                    "SELECT name AS LogicalName, filename AS PhysicalPath, " +
                    "CASE WHEN status & 0x40 = 0x40 THEN 'LOG' ELSE 'DATA/OTHER' END AS FileType " +
                    "FROM master..sysaltfiles WHERE dbid = DB_ID(@name) ORDER BY fileid";
                command.Parameters.Add("@name", SqlDbType.VarChar, 128).Value = name;
                using (SqlDataAdapter adapter = new SqlDataAdapter(command)) adapter.Fill(info.Files);
            }

            using (SqlCommand command = connection.CreateCommand())
            {
                command.CommandText = "SELECT DATABASEPROPERTYEX(@name, 'Status'), " +
                    "DATABASEPROPERTYEX(@name, 'UserAccess')";
                command.Parameters.Add("@name", SqlDbType.VarChar, 128).Value = name;
                using (SqlDataReader reader = command.ExecuteReader())
                {
                    if (reader.Read())
                    {
                        info.DatabaseStatus = Convert.ToString(reader.GetValue(0));
                        info.UserAccess = Convert.ToString(reader.GetValue(1));
                    }
                }
            }
            return info;
        }

        private static void DisplayDatabase(DatabaseInfo info)
        {
            Ui.Section("DATABASE STATUS");
            Console.WriteLine("  Database       : " + info.Name);
            Console.WriteLine("  Engine status  : " + info.DatabaseStatus);
            Console.WriteLine("  User access    : " + info.UserAccess);
            Console.WriteLine("  Status bitmask : " + info.Status + (info.IsSuspect ? "  [SUSPECT FLAG SET]" : ""));
            Console.WriteLine("  Files:");
            for (int i = 0; i < info.Files.Rows.Count; i++)
            {
                DataRow row = info.Files.Rows[i];
                Console.WriteLine("    {0,-12} {1,-22} {2}", row["FileType"], row["LogicalName"], row["PhysicalPath"]);
            }
            WriteLog("Inspected " + info.Name + "; status=" + info.DatabaseStatus +
                "; access=" + info.UserAccess + "; status bitmask=" + info.Status);
        }

        private static void ShowSuspectGuidance(DatabaseInfo info)
        {
            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.WriteLine();
            Console.WriteLine("STOP: SQL Server reports this database as SUSPECT.");
            Console.WriteLine("This build does not blindly clear SUSPECT status or rebuild the log.");
            Console.WriteLine("Those operations can permanently damage recoverable data when the cause");
            Console.WriteLine("is unknown. Preserve every file listed below while SQL Server is stopped,");
            Console.WriteLine("using a separate destination and sufficient disk space.");
            Console.WriteLine("Then inspect SQL Server ERRORLOG and classify the recovery failure.");
            Console.ResetColor();
            Console.WriteLine("Files reported by SQL Server:");
            foreach (DataRow row in info.Files.Rows) Console.WriteLine("  " + row["PhysicalPath"]);
            WriteLog("SUSPECT guidance displayed. No database changes made.");
        }

        private static bool IsOnline(DatabaseInfo info)
        {
            if (!String.Equals(info.DatabaseStatus, "ONLINE", StringComparison.OrdinalIgnoreCase))
            {
                Console.WriteLine("This operation requires ONLINE status. Current status: " + info.DatabaseStatus);
                return false;
            }
            return true;
        }

        private static void BackupDatabase(SqlConnection connection, DatabaseInfo info)
        {
            string path = ReadRequired("Backup path on SQL Server host (e.g. E:\\SQLBackup\\Database.bak)");
            if (path.IndexOf("'") >= 0) throw new ApplicationException("Apostrophes are not allowed in backup paths.");
            // The path belongs to the SQL Server host, so local File.Exists() is not reliable
            // when the utility is run remotely. Omit INIT to avoid overwriting existing media.
            string sql = "BACKUP DATABASE " + QuoteIdentifier(info.Name) +
                " TO DISK = N'" + path + "' WITH STATS = 10";
            ExecuteNonQuery(connection, sql, 0);
            WriteLog("Backup command completed: " + path);
            Console.WriteLine("Backup command completed. Verify the file on the SQL Server host.");
        }

        private static bool RunCheckDb(SqlConnection connection, string database, bool repair)
        {
            string sql = repair
                ? "DBCC CHECKDB (" + QuoteIdentifier(database) + ", REPAIR_ALLOW_DATA_LOSS) WITH ALL_ERRORMSGS"
                : "DBCC CHECKDB (" + QuoteIdentifier(database) + ") WITH ALL_ERRORMSGS";
            bool summaryFound = false;
            bool cleanSummary = false;
            WriteLog("Starting " + sql);

            SqlInfoMessageEventHandler handler = delegate(object sender, SqlInfoMessageEventArgs e)
            {
                foreach (SqlError error in e.Errors)
                {
                    string message = error.Message == null ? "" : error.Message;
                    Console.WriteLine("  " + message);
                    WriteLog("DBCC: " + message);
                    CaptureCheckDbSummary(message, ref summaryFound, ref cleanSummary);
                }
            };
            connection.InfoMessage += handler;
            try
            {
                using (SqlCommand command = connection.CreateCommand())
                {
                    command.CommandText = sql;
                    command.CommandTimeout = 0;
                    using (SqlDataReader reader = command.ExecuteReader())
                    {
                        do
                        {
                            while (reader.Read())
                            {
                                StringBuilder line = new StringBuilder();
                                for (int i = 0; i < reader.FieldCount; i++)
                                {
                                    if (i > 0) line.Append(" | ");
                                    if (!reader.IsDBNull(i)) line.Append(Convert.ToString(reader.GetValue(i)));
                                }
                                if (line.Length > 0)
                                {
                                    Console.WriteLine("  " + line.ToString());
                                    WriteLog("DBCC row: " + line.ToString());
                                    CaptureCheckDbSummary(line.ToString(), ref summaryFound, ref cleanSummary);
                                }
                            }
                        } while (reader.NextResult());
                    }
                }
            }
            finally { connection.InfoMessage -= handler; }

            if (!summaryFound)
            {
                Ui.Warning("CHECKDB summary not detected. Result is inconclusive.");
                WriteLog("CHECKDB summary not detected for " + database);
                return false;
            }
            if (!cleanSummary)
            {
                Ui.Warning("CHECKDB reported non-zero allocation or consistency errors.");
                WriteLog("CHECKDB reported errors for " + database);
                return false;
            }
            Ui.Success("CHECKDB reports zero allocation and zero consistency errors.");
            WriteLog("CHECKDB clean summary confirmed for " + database);
            return true;
        }

        private static void CaptureCheckDbSummary(string message, ref bool found, ref bool clean)
        {
            if (Regex.IsMatch(message, @"CHECKDB found\s+\d+ allocation errors and\s+\d+ consistency errors",
                RegexOptions.IgnoreCase))
            {
                found = true;
                clean = Regex.IsMatch(message,
                    @"CHECKDB found\s+0 allocation errors and\s+0 consistency errors",
                    RegexOptions.IgnoreCase);
            }
        }

        private static void DestructiveRepair(SqlConnection connection, DatabaseInfo info)
        {
            Ui.Error("LAST-RESORT OPERATION: REPAIR_ALLOW_DATA_LOSS can permanently delete damaged data.");
            Console.Write("  Type exactly REPAIR " + info.Name + " to continue: ");
            if (Console.ReadLine() != "REPAIR " + info.Name)
            {
                Ui.Warning("Cancelled.");
                WriteLog("Destructive repair cancelled.");
                return;
            }
            Console.Write("  Have you created and verified a full backup? Type YES: ");
            if (Console.ReadLine() != "YES")
            {
                Ui.Warning("Cancelled. Create and verify a backup first.");
                return;
            }

            WriteLog("Operator confirmed REPAIR_ALLOW_DATA_LOSS for " + info.Name);
            ExecuteNonQuery(connection, "EXEC sp_dboption N'" + info.Name.Replace("'", "''") +
                "', N'single user', N'true'", 0);
            try
            {
                Ui.Section("REPAIR");
                RunCheckDb(connection, info.Name, true);
                Ui.Section("READ-ONLY VERIFICATION");
                bool verified = RunCheckDb(connection, info.Name, false);
                DatabaseInfo afterRepair = GetDatabaseInfo(connection, info.Name);
                if (verified && String.Equals(afterRepair.DatabaseStatus, "ONLINE", StringComparison.OrdinalIgnoreCase))
                {
                    ExecuteNonQuery(connection, "EXEC sp_dboption N'" + info.Name.Replace("'", "''") +
                        "', N'single user', N'false'", 0);
                    Ui.Success("Verification passed. MULTI_USER restored.");
                    WriteLog("CHECKDB verified clean; MULTI_USER restored for " + info.Name);
                }
                else
                {
                    Ui.Error("Verification is not clean or status is not ONLINE. SINGLE_USER is being retained.");
                    WriteLog("MULTI_USER not restored; verification=" + verified +
                        "; status=" + afterRepair.DatabaseStatus);
                }
                DisplayDatabase(GetDatabaseInfo(connection, info.Name));
                Console.WriteLine("  Validate application data and take a new full backup before production use.");
            }
            catch (Exception ex)
            {
                Ui.Error("Repair/verification failed. Database may remain SINGLE_USER: " + ex.Message);
                WriteLog("Repair sequence failed; SINGLE_USER may remain: " + ex.ToString());
                throw;
            }
        }

        private static object ExecuteScalar(SqlConnection connection, string sql)
        {
            using (SqlCommand command = connection.CreateCommand())
            {
                command.CommandText = sql;
                command.CommandTimeout = 0;
                return command.ExecuteScalar();
            }
        }

        private static void ExecuteNonQuery(SqlConnection connection, string sql, int timeout)
        {
            using (SqlCommand command = connection.CreateCommand())
            {
                command.CommandText = sql;
                command.CommandTimeout = timeout;
                command.ExecuteNonQuery();
            }
        }

        private static string QuoteIdentifier(string value)
        {
            return "[" + value.Replace("]", "]]") + "]";
        }

        private static string ReadRequired(string prompt)
        {
            while (true)
            {
                if (prompt.Length > 0) Console.Write(prompt + ": ");
                string value = Console.ReadLine();
                if (!String.IsNullOrEmpty(value) && value.Trim().Length > 0) return value.Trim();
            }
        }

        private static string ReadPassword(string prompt)
        {
            Console.Write(prompt + ": ");
            StringBuilder password = new StringBuilder();
            while (true)
            {
                ConsoleKeyInfo key = Console.ReadKey(true);
                if (key.Key == ConsoleKey.Enter) break;
                if (key.Key == ConsoleKey.Backspace)
                {
                    if (password.Length > 0) password.Length--;
                }
                else if (!Char.IsControl(key.KeyChar)) password.Append(key.KeyChar);
            }
            Console.WriteLine();
            return password.ToString();
        }

        private static void WriteLog(string message)
        {
            string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " " + message;
            try { File.AppendAllText(_logPath, line + Environment.NewLine); }
            catch { }
            try
            {
                _auditSequence++;
                string audit = _auditSequence.ToString("000000") + "|" +
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "|" +
                    (message == null ? "" : message.Replace("\r", " ").Replace("\n", " "));
                File.AppendAllText(_auditPath, audit + Environment.NewLine);
            }
            catch { }
        }

        private sealed class DatabaseInfo
        {
            public string Name;
            public int Status;
            public bool IsSuspect;
            public string DatabaseStatus;
            public string UserAccess;
            public DataTable Files;
        }
    }
}