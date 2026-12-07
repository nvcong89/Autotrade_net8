using System;

namespace StockPredictor.Utils
{
    public static class Logger
    {
        private static bool _debugMode = false;
        public static void EnableDebug(bool enable = true)
        {
            _debugMode = enable;
        }

        public static void Debug(string message)
        {
            if (!_debugMode) return;

            Console.ForegroundColor = ConsoleColor.DarkGray;
            Console.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] [DEBUG] {message}");
            Console.ResetColor();
        }
        public static void Log(string message)
        {
            string timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff");
            Console.WriteLine($"[{timestamp}] {message}");
        }

        public static void Info(string message)
        {
            Console.ForegroundColor = ConsoleColor.Cyan;
            Log($"[INFO] {message}");
            Console.ResetColor();
        }

        public static void Success(string message)
        {
            Console.ForegroundColor = ConsoleColor.Green;
            Log($"[OK] {message}");
            Console.ResetColor();
        }

        public static void Error(string message)
        {
            Console.ForegroundColor = ConsoleColor.Red;
            Log($"[ERROR] {message}");
            Console.ResetColor();
        }

        public static void Warning(string message)
        {
            Console.ForegroundColor = ConsoleColor.Yellow;
            Log($"[CẢNH BÁO] {message}");
            Console.ResetColor();
        }

    }
}
