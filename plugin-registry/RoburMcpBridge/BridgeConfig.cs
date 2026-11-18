// RoburMcpBridge — BridgeConfig (v0.4.6; аудиты по ТЗ v0.4.1/0.4.2)
using System.Diagnostics;
using System.Text;



namespace RoburMcpBridge
{
    internal static class BridgeConfig
    {
        // ТЗ v0.4.6-fix SMELL 8: pid кешируется один раз — GetCurrentProcess()
        // открывает нативный handle на каждый вызов
        public static readonly int CurrentPid = Process.GetCurrentProcess().Id;

        public static readonly string PipeName = "Topomatic.RoburMcpBridge." + CurrentPid + ".v1";
        public const string BridgeVersion = "0.4.6";
        public const int ProtocolVersion = 1;
        public const int MaxMessageBytes = 1024 * 1024;
        public const int MaxArgs = 64;
        // ТЗ v0.4.0 H4.2: предел длины одной строки в санитайзере — защита от
        // гигантских строк в ответе (потеря данных / INTERNAL_ERROR на сериализации).
        public const int MaxStringLength = 64 * 1024;
        // ТЗ v0.4.1 M-1: кумулятивный бюджет санитайзера (UTF-8 байты строк) —
        // 5000 строк × 64 KiB иначе дают ~320 MB и падение на сериализации.
        public const int MaxSerializedBytes = 512 * 1024;
        // ТЗ v0.4.1 H-4/M-7: ограничители имени и пути проекта (net48, long path
        // не гарантирован; запас на config/, Модели/ и ~backup).
        public const int MaxProjectNameLength = 100;
        public const int MaxProjectPathLength = 200;
        // ТЗ v0.4.1 H-пред: таймаут ожидания клиента на пайпе — по таймауту цикл
        // ServerLoopAsync итерирует и повторяет публикацию реестра (H3 v0.4.0).
        public const int WaitForConnectionTimeoutMs = 30000;
        public const int MaxListedCommands = 20000;
        public const int ExecuteTimeoutMs = 60000;
        public const int MaxExecuteTimeoutMs = 300000;
        public const int CommandTimeoutMs = 60000;
        public const int MaxSerializeDepth = 8;
        public const int MaxSerializeItems = 5000;
        // Б6: лимит рекурсии JavaScriptSerializer — 100 (по умолчанию), а не MaxSerializeDepth:
        // глубина результата + обёртка ответа при лимите 8 приводит к исключению сериализатора.
        public const int JsonRecursionLimit = 100;
        public const int UiReadyTimeoutMs = 60000;
        public const int UiReadyAttemptTimeoutMs = 2000;
        public const int UiReadyRetryIntervalMs = 500;
        // v0.3.6 (async execute): TTL завершённых задач в AsyncJobs — 60 минут после
        // CompletedUtc; незавершённые (QUEUED/RUNNING) живут, пока жив мост.
        public const long AsyncJobTtlMs = 3600000L;

        public static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);
    }
}
