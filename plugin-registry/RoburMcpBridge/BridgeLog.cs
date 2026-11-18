// RoburMcpBridge — BridgeLog (v0.4.6; журнал bridge.log; W15: BridgeTraceLock вместо typeof)
using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;



namespace RoburMcpBridge
{
    internal static class BridgeLog
    {
        private static readonly object Sync = new object();

        private static string LogDir
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Topomatic", "RoburMcpBridge");
            }
        }

        public static void Error(string where, Exception ex)
        {
            string text = where + ": " + (ex == null ? "unknown" : ex.GetType().Name + ": " + ex.Message);
            Write("ERROR", text);
        }

        public static void Warn(string message)
        {
            Write("WARN", message);
        }

        public static void Info(string message)
        {
            Write("INFO", message);
        }

        private static void Write(string level, string message)
        {
            try
            {
                lock (Sync)
                {
                    string dir = LogDir;
                    if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                    string line = DateTime.Now.ToString("o", CultureInfo.InvariantCulture)
                        + " [" + level + "] " + message + Environment.NewLine;
                    File.AppendAllText(Path.Combine(dir, "bridge.log"), line, BridgeConfig.Utf8);
                }
            }
            catch
            {
                // Логирование не должно ломать мост
            }
        }
    }

    internal static class BridgeTrace
    {
        private static readonly string FilePath =
            System.IO.Path.Combine(System.IO.Path.GetTempPath(), "roburmcp-bootstrap.log");

        // ТЗ v0.4.6 W15: приватный lock-объект вместо lock(typeof(BridgeTrace)) —
        // блокировка по Type захватывает замок типа для ВСЕХ кода в процессе
        private static readonly object BridgeTraceLock = new object();

        // Трассировка включается только по ROBUR_MCP_TRACE=1, чтобы не писать файл в TEMP
        // при обычной работе; штатные этапы пишутся в bridge.log через BridgeLog.
        private static readonly bool Enabled =
            Environment.GetEnvironmentVariable("ROBUR_MCP_TRACE") == "1";

        public static void Write(string stage)
        {
            if (!Enabled) return;
            // ТЗ v0.4.4 L-11: AppendAllText под lock — параллельные потоки (bootstrap,
            // UI-команды) иначе перемешивали строки трассировки
            lock (BridgeTraceLock)
            {
                try
                {
                    System.IO.File.AppendAllText(FilePath,
                        DateTime.Now.ToString("o", CultureInfo.InvariantCulture)
                        + " [" + BridgeConfig.CurrentPid + "] " + stage + Environment.NewLine);
                }
                catch { }
            }
        }
    }
}
