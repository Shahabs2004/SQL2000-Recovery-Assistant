using System;

namespace SQL2000RecoveryAssistant
{
    // Shared console presentation. Keep this compatible with C# 2.0 / .NET 2.0.
    internal sealed class Ui
    {
        private const int Width = 92;

        public static void Header(string title, string subtitle)
        {
            Console.Clear();
            Rule('=');
            Center("SQL2000  /  RECOVERY ASSISTANT");
            Center("LEGACY DATABASE OPERATIONS CONSOLE");
            Rule('=');
            Console.WriteLine();
            Console.ForegroundColor = ConsoleColor.Cyan;
            Console.WriteLine("  " + title.ToUpperInvariant());
            Console.ResetColor();
            if (!String.IsNullOrEmpty(subtitle))
                Console.WriteLine("  " + Clip(subtitle, Width - 4));
            Rule('-');
        }

        public static void Dashboard(string server, string database, string state, string access)
        {
            Console.WriteLine();
            Console.ForegroundColor = ConsoleColor.DarkCyan;
            Console.WriteLine("  CONNECTION");
            Console.ResetColor();
            Console.WriteLine("  Server   : " + Clip(server, 72));
            Console.WriteLine("  Database : " + Clip(database, 72));
            Console.Write("  State    : ");
            Status(state);
            Console.Write("    Access: ");
            Status(access);
            Console.WriteLine();
            Rule('-');
        }

        public static void Section(string title)
        {
            Console.WriteLine();
            Console.ForegroundColor = ConsoleColor.Cyan;
            Console.WriteLine("  " + title.ToUpperInvariant());
            Console.ResetColor();
            Console.WriteLine("  " + new String('-', Math.Min(Width - 4, title.Length + 8)));
        }

        public static void MenuItem(string key, string description)
        {
            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.Write("  [" + key + "]");
            Console.ResetColor();
            Console.WriteLine("  " + description);
        }

        public static void Pause()
        {
            Console.WriteLine();
            Console.ForegroundColor = ConsoleColor.DarkGray;
            Console.Write("  Press ENTER to return to the menu...");
            Console.ResetColor();
            Console.ReadLine();
        }

        public static string ReadChoice()
        {
            Console.WriteLine();
            Console.ForegroundColor = ConsoleColor.Cyan;
            Console.Write("  > ");
            Console.ResetColor();
            string value = Console.ReadLine();
            return value == null ? "" : value.Trim();
        }

        public static string ReadRequired(string prompt)
        {
            while (true)
            {
                Console.Write("  " + prompt + ": ");
                string value = Console.ReadLine();
                if (!String.IsNullOrEmpty(value) && value.Trim().Length > 0) return value.Trim();
                Warning("A value is required.");
            }
        }

        public static void Success(string message) { WriteStatus("OK", message, ConsoleColor.Green); }
        public static void Warning(string message) { WriteStatus("!", message, ConsoleColor.Yellow); }
        public static void Error(string message) { WriteStatus("ERROR", message, ConsoleColor.Red); }
        public static void Info(string message) { WriteStatus("INFO", message, ConsoleColor.Cyan); }

        private static void WriteStatus(string label, string message, ConsoleColor color)
        {
            Console.ForegroundColor = color;
            Console.Write("  [" + label + "] ");
            Console.ResetColor();
            Console.WriteLine(message);
        }

        private static void Status(string value)
        {
            string v = String.IsNullOrEmpty(value) ? "UNKNOWN" : value;
            ConsoleColor color = ConsoleColor.Yellow;
            if (String.Equals(v, "ONLINE", StringComparison.OrdinalIgnoreCase) ||
                String.Equals(v, "MULTI_USER", StringComparison.OrdinalIgnoreCase)) color = ConsoleColor.Green;
            else if (String.Equals(v, "SUSPECT", StringComparison.OrdinalIgnoreCase) ||
                String.Equals(v, "OFFLINE", StringComparison.OrdinalIgnoreCase) ||
                String.Equals(v, "RECOVERY_PENDING", StringComparison.OrdinalIgnoreCase)) color = ConsoleColor.Red;
            Console.ForegroundColor = color;
            Console.Write(v);
            Console.ResetColor();
        }

        private static void Center(string value)
        {
            int left = Math.Max(0, (Width - value.Length) / 2);
            Console.WriteLine(new String(' ', left) + value);
        }

        private static void Rule(char c) { Console.WriteLine("  " + new String(c, Width - 4)); }
        private static string Clip(string value, int max)
        {
            if (value == null) return "";
            return value.Length <= max ? value : value.Substring(0, Math.Max(0, max - 3)) + "...";
        }
    }
}
