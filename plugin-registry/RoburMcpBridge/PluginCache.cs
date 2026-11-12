// RoburMcpBridge — PluginCache (v0.3.8; разбиение Module.cs по ТЗ_038 §3.1 — только перемещение)
using System;
using System.IO;
using System.Threading;



namespace RoburMcpBridge
{
    internal static class PluginCache
    {
        private static readonly string AssemblyName = typeof(PluginCache).Assembly.GetName().Name;
        private static int _scheduled;

        /// <summary>Удалить кэш один раз за процесс (в фоне, с повторами на гонку с записью кэша).</summary>
        public static void InvalidateOnce()
        {
            if (Interlocked.Exchange(ref _scheduled, 1) != 0)
            {
                return;
            }

            ThreadPool.QueueUserWorkItem(delegate { DeleteLoop(); });
        }

        /// <summary>Синхронное удаление (вызывается при остановке моста, в т.ч. на выходе из Robur).</summary>
        public static void DeleteNow()
        {
            DeleteFiles();
        }

        private static void DeleteLoop()
        {
            // Robur пишет файл кэша сразу после Initialize, поэтому первый проход
            // может его не застать — повторяем несколько раз (~1.5 с).
            for (int attempt = 0; attempt < 6; attempt++)
            {
                DeleteFiles();

                try { Thread.Sleep(250); } catch { }
            }
        }

        /// <summary>Удаляет все кэши нашей сборки во всех вариантах Robur. true — что-то удалено.</summary>
        private static bool DeleteFiles()
        {
            bool deleted = false;
            string root = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Topomatic");

            try
            {
                if (!Directory.Exists(root)) return false;

                string pattern = AssemblyName + ".*.json";
                foreach (string variant in Directory.GetDirectories(root))
                {
                    foreach (string version in Directory.GetDirectories(variant))
                    {
                        string assemblies = Path.Combine(version, "assemblies");
                        if (!Directory.Exists(assemblies)) continue;

                        foreach (string file in Directory.GetFiles(assemblies, pattern))
                        {
                            try
                            {
                                File.Delete(file);
                                deleted = true;
                                BridgeLog.Info("plugin cache removed: " + file);
                            }
                            catch (Exception ex)
                            {
                                BridgeLog.Warn("plugin cache delete failed: " + file + " -> " + ex.Message);
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                BridgeLog.Warn("plugin cache scan failed: " + ex.Message);
            }

            return deleted;
        }
    }
}
