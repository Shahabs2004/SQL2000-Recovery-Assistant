using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SqlClient;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;

namespace SQL2000RecoveryAssistant
{
    // Preflight and CHECKDB triage helpers. They never choose or execute a repair level.
    internal sealed class OperationsSafety
    {
        public static void RunPreflight(SqlConnection c, string database, Action<string> log)
        {
            Ui.Section("RECOVERY PREFLIGHT");
            log("PREFLIGHT START database=" + database);
            object dbId = Scalar(c, "SELECT DB_ID(N'" + Lit(database) + "')");
            if (dbId == null || dbId == DBNull.Value)
                throw new ApplicationException("Database does not exist on this SQL Server.");

            DataTable db = Query(c, "SELECT d.status, a.filename, a.size FROM master..sysdatabases d " +
                "LEFT JOIN master..sysaltfiles a ON d.dbid=a.dbid WHERE d.name=N'" + Lit(database) + "' ORDER BY a.fileid");
            string state = Convert.ToString(Scalar(c, "SELECT DATABASEPROPERTYEX(N'" + Lit(database) + "','Status')"));
            string access = Convert.ToString(Scalar(c, "SELECT DATABASEPROPERTYEX(N'" + Lit(database) + "','UserAccess')"));
            long totalPages = 0;
            List<string> files = new List<string>();
            for (int i = 0; i < db.Rows.Count; i++)
            {
                if (db.Rows[i]["size"] != DBNull.Value) totalPages += Convert.ToInt64(db.Rows[i]["size"]);
                if (db.Rows[i]["filename"] != DBNull.Value) files.Add(Convert.ToString(db.Rows[i]["filename"]));
            }
            Console.WriteLine("  Database exists       : YES");
            Console.WriteLine("  Engine state          : " + state);
            Console.WriteLine("  User access           : " + access);
            Console.WriteLine("  Legacy status bitmask : " + Convert.ToString(db.Rows[0]["status"]));
            Console.WriteLine("  Database files found  : " + files.Count);
            log("PREFLIGHT state=" + state + "; access=" + access + "; files=" + files.Count);

            DataTable drives = Query(c, "EXEC master..xp_fixeddrives");
            for (int i = 0; i < files.Count; i++)
            {
                bool exists = false;
                bool isDirectory = false;
                try
                {
                    using (SqlCommand cmd = c.CreateCommand())
                    {
                        cmd.CommandText = "EXEC master..xp_fileexist @filename, @file_exists OUTPUT, @file_is_a_directory OUTPUT";
                        cmd.CommandTimeout = 30;
                        SqlParameter p = cmd.Parameters.Add("@filename", SqlDbType.NVarChar, 255);
                        p.Value = files[i];
                        SqlParameter pe = cmd.Parameters.Add("@file_exists", SqlDbType.Int);
                        pe.Direction = ParameterDirection.Output;
                        SqlParameter pd = cmd.Parameters.Add("@file_is_a_directory", SqlDbType.Int);
                        pd.Direction = ParameterDirection.Output;
                        cmd.ExecuteNonQuery();
                        exists = pe.Value != DBNull.Value && Convert.ToInt32(pe.Value) == 1;
                        isDirectory = pd.Value != DBNull.Value && Convert.ToInt32(pd.Value) == 1;
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine("  File check unavailable : " + files[i] + " (" + ex.Message + ")");
                    log("PREFLIGHT file-check unavailable path=" + files[i] + "; " + ex.Message);
                    continue;
                }
                Console.WriteLine("  File " + (i + 1) + " " + (exists ? "FOUND" : "MISSING") +
                    (isDirectory ? " [directory]" : "") + " : " + files[i]);
                log("PREFLIGHT file path=" + files[i] + "; exists=" + exists + "; directory=" + isDirectory);
                string drive = files[i].Length >= 2 ? files[i].Substring(0, 1).ToUpperInvariant() : "";
                bool driveFound = false;
                for (int d = 0; d < drives.Rows.Count; d++)
                {
                    string driveName = Convert.ToString(drives.Rows[d][0]).Trim().TrimEnd(':').ToUpperInvariant();
                    if (driveName == drive)
                    {
                        driveFound = true;
                        Console.WriteLine("    Drive " + drive + ": free MB = " + Convert.ToString(drives.Rows[d][1]));
                        log("PREFLIGHT drive=" + drive + "; freeMB=" + Convert.ToString(drives.Rows[d][1]));
                        break;
                    }
                }
                if (!driveFound) Console.WriteLine("    Drive free-space data unavailable for " + drive + ":");
            }
            Console.WriteLine("  Allocated database size: " + (totalPages * 8.0 / 1024.0).ToString("N1") + " MB");
            Console.WriteLine();
            if (!String.Equals(state, "ONLINE", StringComparison.OrdinalIgnoreCase))
                Ui.Warning("Database is not ONLINE. Do not run ordinary backup/repair steps until the state and ERRORLOG are understood.");
            else
                Ui.Success("Database metadata preflight completed. This is not a backup or integrity check.");
            Console.WriteLine("  Important: xp_fileexist checks SQL Server host visibility only. It cannot prove MDF/LDF readability,");
            Console.WriteLine("  storage health, free space on every volume, or that a backup is restorable.");
            Console.WriteLine("  Confirm a stopped-service offline copy on separate storage before destructive recovery.");
            log("PREFLIGHT COMPLETE database=" + database + "; state=" + state + "; allocatedMB=" +
                (totalPages * 8.0 / 1024.0).ToString("0.0"));
        }

        public static bool RunCheckDbAnalysis(SqlConnection c, string database, Action<string> log)
        {
            Ui.Section("CHECKDB INTELLIGENCE - READ ONLY");
            Console.WriteLine("  This runs DBCC CHECKDB without a repair option. No database changes are requested.");
            Stopwatch watch = Stopwatch.StartNew();
            List<string> messages = new List<string>();
            bool summaryFound = false;
            bool clean = false;
            int io = 0, allocation = 0, consistency = 0, index = 0, metadata = 0, other = 0;
            string sql = "DBCC CHECKDB (" + Q(database) + ") WITH ALL_ERRORMSGS";
            log("CHECKDB ANALYSIS START database=" + database + "; command=" + sql);
            SqlInfoMessageEventHandler handler = delegate(object sender, SqlInfoMessageEventArgs e)
            {
                foreach (SqlError error in e.Errors)
                {
                    string message = error.Message == null ? "" : error.Message;
                    messages.Add(message);
                    log("CHECKDB ANALYSIS MESSAGE: " + message);
                    CaptureSummary(message, ref summaryFound, ref clean);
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
                            {
                                for (int i = 0; i < reader.FieldCount; i++)
                                {
                                    if (!reader.IsDBNull(i))
                                    {
                                        string value = Convert.ToString(reader.GetValue(i));
                                        if (value.Length > 0)
                                        {
                                            messages.Add(value);
                                            log("CHECKDB ANALYSIS ROW: " + value);
                                            CaptureSummary(value, ref summaryFound, ref clean);
                                        }
                                    }
                                }
                            }
                        } while (reader.NextResult());
                    }
                }
            }
            finally { c.InfoMessage -= handler; watch.Stop(); }

            for (int i = 0; i < messages.Count; i++)
            {
                string m = messages[i];
                // The final CHECKDB summary contains the words "allocation errors" and
                // "consistency errors" even when both counts are zero; do not classify it as damage.
                if (Regex.IsMatch(m, @"CHECKDB found\s+\d+ allocation errors and\s+\d+ consistency errors", RegexOptions.IgnoreCase))
                    continue;
                if (Has(m, new string[] { "823", "824", "825", "I/O error", "operating system error" })) io++;
                else if (Has(m, new string[] { "allocation error", "890", "891", "892", "893" })) allocation++;
                else if (Has(m, new string[] { "8951", "8955", "896", "consistency" })) consistency++;
                else if (Has(m, new string[] { "644", "duplicate key", "index entry", "index row" })) index++;
                else if (Has(m, new string[] { "metadata", "system table", "catalog" })) metadata++;
                else if (m.IndexOf("error", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         m.IndexOf("corrupt", StringComparison.OrdinalIgnoreCase) >= 0) other++;
            }

            Console.WriteLine("  Classification counts (message-level heuristic; categories can overlap):");
            Console.WriteLine("    I/O or storage signals        : " + io);
            Console.WriteLine("    Allocation signals           : " + allocation);
            Console.WriteLine("    Consistency signals          : " + consistency);
            Console.WriteLine("    Index/key signals             : " + index);
            Console.WriteLine("    Metadata/catalog signals      : " + metadata);
            Console.WriteLine("    Other error/corruption lines  : " + other);
            Console.WriteLine("    Explicit CHECKDB summary      : " + (summaryFound ? (clean ? "ZERO / ZERO" : "NON-ZERO") : "NOT DETECTED"));
            Console.WriteLine("    Elapsed seconds               : " + watch.Elapsed.TotalSeconds.ToString("N1"));
            Console.WriteLine();

            if (io > 0)
            {
                Ui.Error("Priority 1: investigate disk, controller, cabling, firmware and Windows System log before any repair.");
                Console.WriteLine("  Do not use repair to mask active storage/I/O failures.");
            }
            if (allocation > 0 || consistency > 0 || index > 0 || metadata > 0)
            {
                Ui.Warning("Database integrity signals detected. Preserve offline copies and review complete CHECKDB output.");
                Console.WriteLine("  Index-only damage may be rebuildable; allocation/consistency/metadata damage requires object-level review.");
                Console.WriteLine("  REPAIR_ALLOW_DATA_LOSS is a last resort and may deallocate rows/pages.");
            }
            if (summaryFound && clean && io == 0 && allocation == 0 && consistency == 0 && index == 0 && metadata == 0 && other == 0)
                Ui.Success("No recognized CHECKDB error signatures and explicit zero/zero summary.");
            else if (!summaryFound)
                Ui.Warning("No final CHECKDB summary was recognized. Treat the result as INCONCLUSIVE.");
            Console.WriteLine("  Recommendations are triage hints, not a repair decision. Always inspect raw output and ERRORLOG.");
            log("CHECKDB ANALYSIS COMPLETE database=" + database + "; io=" + io + "; allocation=" + allocation +
                "; consistency=" + consistency + "; index=" + index + "; metadata=" + metadata +
                "; other=" + other + "; summary=" + summaryFound + "; clean=" + clean +
                "; elapsedSeconds=" + watch.Elapsed.TotalSeconds.ToString("0.0"));
            return summaryFound && clean && io == 0 && allocation == 0 && consistency == 0 && index == 0 && metadata == 0 && other == 0;
        }

        private static void CaptureSummary(string value, ref bool found, ref bool clean)
        {
            if (Regex.IsMatch(value, @"CHECKDB found\s+\d+ allocation errors and\s+\d+ consistency errors", RegexOptions.IgnoreCase))
            {
                found = true;
                clean = Regex.IsMatch(value, @"CHECKDB found\s+0 allocation errors and\s+0 consistency errors", RegexOptions.IgnoreCase);
            }
        }
        private static bool Has(string value, string[] terms)
        {
            for (int i = 0; i < terms.Length; i++)
                if (value.IndexOf(terms[i], StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }
        private static DataTable Query(SqlConnection c, string sql)
        {
            DataTable t = new DataTable();
            using (SqlCommand cmd = c.CreateCommand())
            {
                cmd.CommandText = sql; cmd.CommandTimeout = 60;
                using (SqlDataAdapter a = new SqlDataAdapter(cmd)) a.Fill(t);
            }
            return t;
        }
        private static object Scalar(SqlConnection c, string sql)
        {
            using (SqlCommand cmd = c.CreateCommand()) { cmd.CommandText = sql; cmd.CommandTimeout = 60; return cmd.ExecuteScalar(); }
        }
        private static string Q(string value) { return "[" + value.Replace("]", "]]") + "]"; }
        private static string Lit(string value) { return value.Replace("'", "''"); }
    }
}
