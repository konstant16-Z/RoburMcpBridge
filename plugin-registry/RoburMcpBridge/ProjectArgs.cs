// RoburMcpBridge — ProjectArgs (v0.3.8; разбиение Module.cs по ТЗ_038 §3.1 — только перемещение)
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Topomatic.ApplicationPlatform;



namespace RoburMcpBridge
{
    internal static class ProjectArgs
    {
        /// <summary>
        /// Структурированная ошибка bridge-команды: execute переводит её в error-ответ
        /// с точным кодом (PROJECT_NOT_FOUND и т.п.) вместо INTERNAL_ERROR от обёртки Robur.
        /// </summary>
        public static Dictionary<string, object> ProjectError(string code, string message)
        {
            return new Dictionary<string, object>
            {
                { "status", "error" },
                { "code", code },
                { "message", message }
            };
        }

        public static string At(object[] args, int index)
        {
            if (args == null || args.Length <= index || args[index] == null)
            {
                return null;
            }

            return Convert.ToString(args[index], CultureInfo.InvariantCulture);
        }

        public static string ResolveTemplate(string template, string installedTemplatePath)
        {
            string folder = ToFilePath(installedTemplatePath);
            if (string.IsNullOrWhiteSpace(template))
            {
                // Пока без явного выбора: Road.zip — обычный проект Robur (rbproj).
                string preferred = Path.Combine(folder ?? string.Empty, "Road.zip");
                if (File.Exists(preferred))
                {
                    return preferred;
                }

                if (!string.IsNullOrEmpty(folder) && Directory.Exists(folder))
                {
                    string[] zips = Directory.GetFiles(folder, "*.zip");
                    if (zips.Length > 0)
                    {
                        Array.Sort(zips, StringComparer.OrdinalIgnoreCase);
                        return zips[0];
                    }
                }

                return preferred;
            }

            if (File.Exists(template))
            {
                return Path.GetFullPath(template);
            }

            if (!string.IsNullOrEmpty(folder))
            {
                string combined = Path.Combine(folder, template);
                if (File.Exists(combined))
                {
                    return combined;
                }

                combined = Path.Combine(folder, template + ".zip");
                if (File.Exists(combined))
                {
                    return combined;
                }
            }

            return template;
        }

        public static string ToFilePath(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return value;
            }

            return value.IndexOf("://", StringComparison.Ordinal) >= 0
                ? new Topomatic.FoundationClasses.URI(value).AsFilePath
                : value;
        }

        /// <summary>
        /// Каталог в схеме Robur: FileManager работает с "local:///C:/...",
        /// а не с "file:///C:/..." (последний не резолвится и даёт пустой Fullpath).
        /// </summary>
        public static string ToLocalUri(string folderPath)
        {
            Topomatic.FoundationClasses.URI uri = new Topomatic.FoundationClasses.URI(folderPath);
            if (!string.IsNullOrEmpty(uri.Scheme))
            {
                uri.Scheme = "local";
            }

            return uri.AsAbsoluteUri;
        }

        public static Dictionary<string, object> Describe(Project project)
        {
            Dictionary<string, object> result = new Dictionary<string, object>
            {
                { "status", "ok" },
                { "opened", project != null }
            };

            if (project != null)
            {
                result["alias"] = project.Alias;
                if (project.TargetProjectUri != null)
                {
                    result["uri"] = project.TargetProjectUri.AsAbsoluteUri;
                }
            }

            return result;
        }
    }
}
