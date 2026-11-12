// RoburMcpBridge — Allowlist (v0.3.8; разбиение Module.cs по ТЗ_038 §3.1 — только перемещение)
using System;
using System.Collections.Generic;
using System.IO;



namespace RoburMcpBridge
{
    /// <summary>
    /// О2 (C9): белый список команд для execute. Файл
    /// %LocalAppData%\Topomatic\RoburMcpBridge\allowlist.txt — один UID на строку,
    /// '#' начинает комментарий. Перечитывается при каждом execute/list_commands.
    /// Отсутствие файла или ошибка чтения = пустой список = запрет всего (безопаснее):
    /// execute возвращает NOT_ALLOWED, list_commands помечает allowed=false.
    /// </summary>
    internal static class Allowlist
    {
        public static string FilePath
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Topomatic", "RoburMcpBridge", "allowlist.txt");
            }
        }

        public static HashSet<string> Load()
        {
            HashSet<string> result = new HashSet<string>(StringComparer.Ordinal);
            try
            {
                if (!File.Exists(FilePath)) return result;

                foreach (string line in File.ReadAllLines(FilePath, BridgeConfig.Utf8))
                {
                    string trimmed = (line ?? string.Empty).Trim();
                    if (trimmed.Length == 0 || trimmed.StartsWith("#", StringComparison.Ordinal)) continue;
                    result.Add(trimmed);
                }
            }
            catch (Exception ex)
            {
                BridgeLog.Error("Allowlist.Load", ex);
            }
            return result;
        }
    }
}
