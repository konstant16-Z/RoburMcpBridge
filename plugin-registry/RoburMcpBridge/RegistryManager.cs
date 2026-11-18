// RoburMcpBridge — RegistryManager (v0.4.6; реестр экземпляров (PublishEntry -> bool, повторы H3))
using System.ComponentModel;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Web.Script.Serialization;
using System.Windows.Forms;



namespace RoburMcpBridge
{
    internal static class RegistryManager
    {
        private static string GetRegistryDir()
        {
            string dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Topomatic", "RoburMcpBridge", "instances");
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            return dir;
        }

        private static string GetRegistryPath()
        {
            return Path.Combine(GetRegistryDir(), BridgeConfig.CurrentPid + ".json");
        }

        /// <summary>
        /// ТЗ v0.4.0 H3: возвращает true только при фактической записи реестра.
        /// Ошибка не глотается без следа: пишется в bridge.log, вызывающий (ServerLoopAsync)
        /// повторяет публикацию до успеха — иначе мост работает, но клиент его не видит.
        /// </summary>
        public static bool PublishEntry()
        {
            try
            {
                string path = GetRegistryPath();
                string tmpPath = path + ".tmp";

                // ТЗ v0.4.5 L-3: Process в using — StartTime открывает нативный handle
                // до GC; иначе он висит до финализатора
                int pid;
                string startTimeUtc;
                using (Process p = Process.GetCurrentProcess())
                {
                    pid = p.Id;
                    try
                    {
                        startTimeUtc = p.StartTime.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture);
                    }
                    catch (Exception ex)
                    {
                        // M4: для текущего процесса StartTime доступен; fallback — только аварийный
                        BridgeLog.Error("PublishEntry(StartTime)", ex);
                        startTimeUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
                    }
                }

                Dictionary<string, object> entry = new Dictionary<string, object>
                {
                    { "pid", pid },
                    { "processStartTimeUtc", startTimeUtc },
                    { "pipeName", BridgeConfig.PipeName },
                    { "protocolVersion", BridgeConfig.ProtocolVersion },
                    { "bridgeVersion", BridgeConfig.BridgeVersion },
                    { "product", Application.ProductName }
                };

                JavaScriptSerializer serializer = BridgeJson.CreateSerializer();
                string json = serializer.Serialize(entry);

                File.WriteAllText(tmpPath, json, BridgeConfig.Utf8);
                if (File.Exists(path))
                {
                    File.Replace(tmpPath, path, null);
                }
                else
                {
                    File.Move(tmpPath, path);
                }

                BridgeLog.Info("registry published: " + path + " pipe=" + BridgeConfig.PipeName);
                CleanupDeadEntries();
                return true;
            }
            catch (Exception ex)
            {
                BridgeLog.Error("PublishEntry", ex);
                return false;
            }
        }

        public static void UnpublishEntry()
        {
            try
            {
                string path = GetRegistryPath();
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch (Exception ex)
            {
                BridgeLog.Error("UnpublishEntry", ex);
            }
        }

        /// <summary>
        /// H1: удаляются только заведомо мёртвые записи. AccessDenied не считается смертью
        /// процесса, битый JSON переименовывается в .corrupt.*, а не удаляется.
        /// </summary>
        private static void CleanupDeadEntries()
        {
            try
            {
                string dir = GetRegistryDir();
                int selfPid = BridgeConfig.CurrentPid;

                foreach (string file in Directory.GetFiles(dir, "*.json"))
                {
                    try
                    {
                        string text = File.ReadAllText(file, BridgeConfig.Utf8);
                        JavaScriptSerializer serializer = BridgeJson.CreateSerializer();
                        Dictionary<string, object> entry = serializer.Deserialize<Dictionary<string, object>>(text);

                        if (entry == null || !entry.ContainsKey("pid") || entry["pid"] == null)
                        {
                            RenameCorrupt(file);
                            continue;
                        }

                        int pid = Convert.ToInt32(entry["pid"], CultureInfo.InvariantCulture);
                        if (pid == selfPid) continue;

                        DateTime expectedStart;
                        DateTime.TryParse(
                            entry.ContainsKey("processStartTimeUtc") ? entry["processStartTimeUtc"] as string : null,
                            CultureInfo.InvariantCulture,
                            DateTimeStyles.RoundtripKind,
                            out expectedStart);

                        bool dead = false;
                        try
                        {
                            using (Process proc = Process.GetProcessById(pid))
                            {
                                // PID reuse: тот же pid, но уже другой процесс
                                DateTime actualStart = proc.StartTime.ToUniversalTime();
                                if (expectedStart != DateTime.MinValue &&
                                    Math.Abs((actualStart - expectedStart.ToUniversalTime()).TotalSeconds) > 2.0)
                                {
                                    dead = true;
                                }
                            }
                        }
                        catch (ArgumentException)
                        {
                            dead = true; // процесса с таким pid нет
                        }
                        catch (InvalidOperationException)
                        {
                            dead = true; // процесс уже завершился
                        }
                        catch (Win32Exception wex)
                        {
                            // 5 = AccessDenied: процесс жив, но недоступен — запись сохраняем
                            BridgeLog.Warn("cleanup: pid " + pid + " not accessible (" + wex.NativeErrorCode + ")");
                            dead = false;
                        }

                        if (dead)
                        {
                            try { File.Delete(file); } catch { }
                        }
                    }
                    catch (IOException)
                    {
                        // ТЗ v0.4.6 W9: временная ошибка I/O (конкурентное чтение, блокировка
                        // антивирусом) — НЕ переименовываем валидный файл живого экземпляра
                        BridgeLog.Warn("cleanup: transient I/O on " + Path.GetFileName(file) + " — skipped");
                    }
                    catch (UnauthorizedAccessException)
                    {
                        // ТЗ v0.4.6 W9: нет доступа — файл живого экземпляра не трогаем
                        BridgeLog.Warn("cleanup: access denied on " + Path.GetFileName(file) + " — skipped");
                    }
                    catch (Exception)
                    {
                        // битый JSON / чужой формат — в .corrupt.*
                        RenameCorrupt(file);
                    }
                }
            }
            catch (Exception ex)
            {
                BridgeLog.Error("CleanupDeadEntries", ex);
            }
        }

        private static void RenameCorrupt(string file)
        {
            try
            {
                string corruptPath = file + ".corrupt." + DateTime.UtcNow.Ticks;
                File.Move(file, corruptPath);
            }
            catch { }
        }
    }
}
