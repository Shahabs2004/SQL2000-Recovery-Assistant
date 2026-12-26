using System;
using System.Data;
using System.Data.SqlClient;
using System.IO;
using System.Text;

namespace SQL2000RecoveryAssistant
{
    internal sealed class Program
    {
        private static string _logPath;

        private static void Main(string[] args)
        {
            Console.Title = "SQL2000 Recovery Assistant | Legacy Database Recovery";\n            try { Console.WindowWidth = 100; Console.BufferWidth = 100; } catch { }
            _logPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "Recovery_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".log");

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
                Console.WriteLine("Log: " + _logPath);
                Console.WriteLine("Press ENTER to exit.");
                Console.ReadLine();
            }
        }


        private static void ShowIntro()
        {
            Console.Clear();
            Console.ForegroundColor = ConsoleColor.Cyan;
            Console.WriteLine("  +----------------------------------------------------------+");
            Console.WriteLine("  |                                                          |");
            Console.WriteLine("  |   _____  ____  _      ____  ____  ____  ____  ____       |");
            Console.WriteLine("  |  / ____|/ __ \\| |    / __ \\/ __ \\/ __ \\/ __ \\/ __ \\      |");
            Console.WriteLine("  | | (___ | |  | | |   | |  | | |  | | |  | |  | |  | |     |");
            Console.WriteLine("  |  \\___ \\| |  | | |   | |  | | |  | | |  | |  | |  | |     |");
            Console.WriteLine("  |  ____) | |__| | |___| |__| | |__| | |__| |__| |__| |     |");
            Console.WriteLine("  | |_____/ \\____/|______\\____/ \\____/ \\____/\\____/      |");
            Console.WriteLine("  |                                                          |");
            Console.WriteLine("  |             SQL SERVER 2000 RECOVERY ASSISTANT           |");
            Console.WriteLine("  |                                                          |");
            Console.WriteLine("  +----------------------------------------------------------+");
            Console.ResetColor();
            Console.ForegroundColor = ConsoleColor.Gray;
            Console.WriteLine("       Legacy database diagnostics and recovery toolkit");
            Console.WriteLine("                    Safe-first edition");
            Console.WriteLine();
            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.WriteLine("                    Program by Shahab Sadeghi");
            Console.ResetColor();
            Console.WriteLine();
            Console.WriteLine("  ------------------------------------------------------------");
            Console.WriteLine("  Protect your original database files before any repair.");
            Console.WriteLine("  ------------------------------------------------------------");
            Console.WriteLine();
        }

        private static void RunMenu(SqlConnection connection, DatabaseInfo info)
        {
            while (true)
            {
                Console.WriteLine();
                Console.WriteLine("1. Refresh database status");
                Console.WriteLine("2. Full backup (database must be ONLINE)");
                Console.WriteLine("3. Run DBCC CHECKDB (read-only)");
                Console.WriteLine("4. Repair with REPAIR_ALLOW_DATA_LOSS (destructive)");
                Console.WriteLine("5. Export SQL Server 2000 maintenance script library");
                Console.WriteLine("6. Interactive database fixes / maintenance");
                Console.WriteLine("7. SUSPECT database recovery / automated repair");
                Console.WriteLine("0. Exit");
                Console.Write("Select: ");
                string choice = Console.ReadLine();

                if (choice == "0") return;
                if (choice == "1")
                {
                    info = GetDatabaseInfo(connection, info.Name);
                    DisplayDatabase(info);
                }
                else if (choice == "2")
                {
                    info = GetDatabaseInfo(connection, info.Name);
                    if (IsOnline(info)) BackupDatabase(connection, info);
                }
                else if (choice == "3")
                {
                    info = GetDatabaseInfo(connection, info.Name);
                    if (IsOnline(info)) RunCheckDb(connection, info.Name, false);
                }
                else if (choice == "4")
                {
                    info = GetDatabaseInfo(connection, info.Name);
                    if (IsOnline(info)) DestructiveRepair(connection, info);
                }
                else if (choice == "5")
                {
                    string folder = MaintenanceScripts.ExportAll(AppDomain.CurrentDomain.BaseDirectory);
                    WriteLog("Exported maintenance script library to " + folder);
                    Console.WriteLine("Maintenance scripts exported to:");
                    Console.WriteLine(folder);
                    Console.WriteLine("Review each .sql file before running it. Destructive scripts default to preview/commented mode.");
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
                else Console.WriteLine("Invalid selection.");
            }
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
            Console.WriteLine();
            Console.WriteLine("Database: " + info.Name);
            Console.WriteLine("sysdatabases status bitmask: " + info.Status);
            Console.WriteLine("Status: " + info.DatabaseStatus);
            Console.WriteLine("User access: " + info.UserAccess);
            Console.WriteLine("SUSPECT flag: " + (info.IsSuspect ? "YES" : "NO"));
            Console.WriteLine("Database files:");
            foreach (DataRow row in info.Files.Rows)
                Console.WriteLine("    " + row["FileType"] + " | " + row["LogicalName"] + " | " + row["PhysicalPath"]);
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

        private static void RunCheckDb(SqlConnection connection, string database, bool repair)
        {
            string sql = repair
                ? "DBCC CHECKDB (" + QuoteIdentifier(database) + ", REPAIR_ALLOW_DATA_LOSS) WITH ALL_ERRORMSGS"
                : "DBCC CHECKDB (" + QuoteIdentifier(database) + ") WITH ALL_ERRORMSGS";
            WriteLog("Starting " + sql);

            SqlInfoMessageEventHandler handler = delegate(object sender, SqlInfoMessageEventArgs e)
            {
                foreach (SqlError error in e.Errors)
                {
                    Console.WriteLine("DBCC: " + error.Message);
                    WriteLog("DBCC: " + error.Message);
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
                                    Console.WriteLine(line.ToString());
                                    WriteLog("DBCC row: " + line.ToString());
                                }
                            }
                        } while (reader.NextResult());
                    }
                }
            }
            finally { connection.InfoMessage -= handler; }
            WriteLog("DBCC command finished for " + database);
        }

        private static void DestructiveRepair(SqlConnection connection, DatabaseInfo info)
        {
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine("WARNING: REPAIR_ALLOW_DATA_LOSS can delete damaged data.");
            Console.ResetColor();
            Console.Write("Type exactly REPAIR " + info.Name + " to continue: ");
            if (Console.ReadLine() != "REPAIR " + info.Name)
            {
                Console.WriteLine("Cancelled.");
                WriteLog("Destructive repair cancelled.");
                return;
            }
            Console.Write("Have you created and verified a full backup? Type YES: ");
            if (Console.ReadLine() != "YES")
            {
                Console.WriteLine("Cancelled. Create and verify a backup first.");
                return;
            }

            WriteLog("Operator confirmed REPAIR_ALLOW_DATA_LOSS for " + info.Name);
            ExecuteNonQuery(connection, "EXEC sp_dboption N'" + info.Name.Replace("'", "''") +
                "', N'single user', N'true'", 0);
            try { RunCheckDb(connection, info.Name, true); }
            finally
            {
                try
                {
                    ExecuteNonQuery(connection, "EXEC sp_dboption N'" + info.Name.Replace("'", "''") +
                        "', N'single user', N'false'", 0);
                    WriteLog("Attempted to restore MULTI_USER.");
                }
                catch (Exception ex)
                {
                    WriteLog("WARNING: Could not restore MULTI_USER: " + ex.Message);
                    Console.WriteLine("WARNING: Could not restore MULTI_USER: " + ex.Message);
                }
            }
            DatabaseInfo after = GetDatabaseInfo(connection, info.Name);
            DisplayDatabase(after);
            Console.WriteLine("Run CHECKDB again and validate application data before production use.");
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
            string value;
            do
            {
                if (prompt.Length > 0) Console.Write(prompt + ": ");
                value = Console.ReadLine();
            } while (String.IsNullOrEmpty(value));
            return value.Trim();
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
            string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + message;
            try { File.AppendAllText(_logPath, line + Environment.NewLine); }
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