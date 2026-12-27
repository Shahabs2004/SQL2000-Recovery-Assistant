using System;

namespace SQL2000RecoveryAssistant
{
    internal sealed class Ui
    {
        public static void Header(string title, string subtitle)
        {
            Console.Clear();
            Console.ForegroundColor = ConsoleColor.Cyan;
            Console.WriteLine("  +================================================================================+");
            Console.WriteLine("  |  SQL2000 RECOVERY ASSISTANT                                                    |");
            Console.WriteLine("  +================================================================================+");
            Console.ResetColor();
            Console.WriteLine("  " + title);
            if (!String.IsNullOrEmpty(subtitle)) Console.WriteLine("  " + subtitle);
            Console.WriteLine("  " + new String('-', 80));
        }

        public static void Section(string title)
        {
            Console.WriteLine();
            Console.ForegroundColor = ConsoleColor.Cyan;
            Console.WriteLine("  " + title);
            Console.ResetColor();
            Console.WriteLine("  " + new String('-', Math.Min(76, title.Length + 8)));
        }

        public static void MenuItem(string key, string description)
        {
            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.Write("  [" + key + "] ");
            Console.ResetColor();
            Console.WriteLine(description);
        }

        public static string ReadChoice()
        {
            Console.WriteLine();
            Console.Write("  Select an option: ");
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

        public static void Success(string message)
        {
            Console.ForegroundColor = ConsoleColor.Green;
            Console.WriteLine("  " + message);
            Console.ResetColor();
        }

        public static void Warning(string message)
        {
            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.WriteLine("  " + message);
            Console.ResetColor();
        }

        public static void Error(string message)
        {
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine("  " + message);
            Console.ResetColor();
        }
    }
}
