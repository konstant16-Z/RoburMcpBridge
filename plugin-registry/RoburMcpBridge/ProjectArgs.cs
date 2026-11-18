// RoburMcpBridge — ProjectArgs (v0.4.6; project_* tools: ТЗ_039 + аудиты; перечисление дерева —
// ModelProject.GetModelIds(), ТЗ v0.4.0: GetChilds контейнеров наполняется лениво из SoftReferences
// и у свежесозданных/незагруженных папок пуст — наблюдение приёмки v0.3.9 и отчёт 31)
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Topomatic.ApplicationPlatform;
using Topomatic.ApplicationPlatform.Core;
using Topomatic.ApplicationPlatform.Plugins;
using Topomatic.FoundationClasses;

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

        /// <summary>
        /// Контейнмент файла ВНУТРИ каталога (строго: равенство не проходит —
        /// «C:\Dir\evil» не совпадает с «C:\Dir-evil\»). ТЗ v0.4.1 H2.
        /// </summary>
        public static bool IsInsideDir(string fullPath, string dirPath)
        {
            if (string.IsNullOrEmpty(fullPath) || string.IsNullOrEmpty(dirPath))
            {
                return false;
            }

            try
            {
                string full = Path.GetFullPath(fullPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                string dir = Path.GetFullPath(dirPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (string.IsNullOrEmpty(dir)) return false;
                return full.StartsWith(dir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Контейнмент «внутри или равен» (ТЗ v0.4.2 H-2): для сценария 3.6, где folder
        /// уже оканчивается на имя проекта — fullFolder == targetDirAbs легален.
        /// </summary>
        public static bool IsInsideDirOrEqual(string fullPath, string dirPath)
        {
            if (string.IsNullOrEmpty(fullPath) || string.IsNullOrEmpty(dirPath))
            {
                return false;
            }

            try
            {
                string full = Path.GetFullPath(fullPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                string dir = Path.GetFullPath(dirPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (string.IsNullOrEmpty(dir)) return false;
                if (string.Equals(full, dir, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
                return full.StartsWith(dir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        private static readonly HashSet<string> ReservedWindowsNames =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "CON", "PRN", "AUX", "NUL",
                "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
                "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
            };

        /// <summary>
        /// Нормализация клиентского пути (v0.4.2, live-находка): схлопывает серии
        /// бэкслешей mid-path — .NET Framework Path.GetFullPath на net48 бросает
        /// ArgumentException «Путь содержит недопустимые знаки» для "C:\a\\b",
        /// тогда как клиент (агент) часто присылает удвоенные бэкслеши из JSON.
        /// UNC-префикс ("\\server\share") сохраняется.
        /// </summary>
        public static string NormalizeClientPath(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return path;
            }

            // ТЗ v0.4.3 UNC edge: считаем ВЕДУЩИЕ разделители; ≥2 → префикс \\ (UNC),
            // ==1 → \ (rooted), 0 → без префикса; остаток схлопываем без ведущих.
            // Раньше "\\\\server\\share" давал "\\\server\share" (три ведущих).
            int leading = 0;
            while (leading < path.Length && (path[leading] == '\\' || path[leading] == '/'))
            {
                leading++;
            }

            bool uncLeading = leading >= 2;
            string prefix = uncLeading ? @"\\"
                : (leading > 0 ? "\\" : string.Empty);

            string rest = path.Substring(leading);
            var sb = new System.Text.StringBuilder(prefix.Length + rest.Length);
            sb.Append(prefix);
            int i = 0;
            while (i < rest.Length)
            {
                char ch = rest[i];
                if (ch == '\\' || ch == '/')
                {
                    sb.Append('\\');
                    while (i < rest.Length && (rest[i] == '\\' || rest[i] == '/'))
                    {
                        i++;
                    }
                }
                else
                {
                    sb.Append(ch);
                    i++;
                }
            }

            return sb.ToString();
        }

        /// <summary>
        /// Санитизация имени проекта (ТЗ v0.4.1 H-4). Возвращает null при успехе
        /// (sanitizedName заполнен) или текст ошибки INVALID_ARGS:
        /// 1) сегменты "." / ".." — INVALID_ARGS (Path.Combine выйдет за папку);
        /// 2) \ / : * ? " &lt; &gt; | → «_» (nameChanged);
        /// 3) хвостовые "." и пробелы → «_» (Windows отбрасывает → коллизия);
        /// 4) зарезервированные имена Windows — INVALID_ARGS;
        /// 5) пустое после санитизации — INVALID_ARGS;
        /// 6) длина &gt; maxNameLength — INVALID_ARGS.
        /// </summary>
        public static string SanitizeProjectName(string name, int maxNameLength, out string sanitizedName)
        {
            sanitizedName = null;
            if (string.IsNullOrWhiteSpace(name))
            {
                return "name is required";
            }

            string clean = name.Trim();

            // 1) сегменты "." / ".." — до замены символов
            string[] segments = clean.Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string segment in segments)
            {
                if (segment == "." || segment == "..")
                {
                    return "name contains '.' or '..' path segments: " + name;
                }
            }

            // 2) символы, недопустимые в имени каталога/файла Windows
            string invalid = new string(Path.GetInvalidFileNameChars());
            foreach (char ch in invalid)
            {
                clean = clean.Replace(ch, '_');
            }

            // 3) хвостовые "." и пробелы — Windows их отбрасывает (коллизия) → заменяем
            //    каждый на «_» в конец (ТЗ v0.4.1 H-4)
            int keepEnd = clean.Length;
            while (keepEnd > 0 && (clean[keepEnd - 1] == '.' || clean[keepEnd - 1] == ' '))
            {
                keepEnd--;
            }

            if (keepEnd < clean.Length)
            {
                clean = clean.Substring(0, keepEnd) + new string('_', clean.Length - keepEnd);
            }

            if (clean.Length == 0 || clean.Trim('_', ' ').Length == 0)
            {
                return "name is empty after sanitization: " + name;
            }

            // 4) зарезервированные имена Windows — по имени ДО ПЕРВОЙ точки:
            //    «CON.txt» и «CON.tar.gz» Windows резолвит в устройство так же, как «CON»
            //    (GetFileNameWithoutExtension давал «CON.tar» и промахивался — ТЗ v0.4.3 M-1)
            int firstDot = clean.IndexOf('.');
            string baseName = firstDot < 0 ? clean : clean.Substring(0, firstDot);
            if (ReservedWindowsNames.Contains(clean) || ReservedWindowsNames.Contains(baseName))
            {
                return "name is a reserved Windows device name: " + clean;
            }

            // 6) длина
            if (clean.Length > maxNameLength)
            {
                return "name is too long (" + clean.Length + " > " + maxNameLength + "): " + clean;
            }

            sanitizedName = clean;
            return null;
        }

        /// <summary>
        /// Валидация имени ЭЛЕМЕНТА дерева (модель/папка в create_model/create_folder) —
        /// ТЗ v0.4.4 M-3. Строже SanitizeProjectName: путь-разделители и ":" отклоняются
        /// (":" ломает разбор pathid), недопустимые символы НЕ заменяются, а отклоняются.
        /// Возвращает null при успехе (clean заполнен) или текст ошибки INVALID_ARGS.
        /// </summary>
        public static string SanitizeItemName(string name, out string clean)
        {
            clean = null;
            if (string.IsNullOrWhiteSpace(name))
            {
                return "name is required";
            }

            clean = name.Trim();

            if (clean.IndexOf('/') >= 0 || clean.IndexOf('\\') >= 0)
            {
                return "name contains path separators";
            }

            // Не Contains(".."): имена вида «Трасса..1» легальны, опасен точный сегмент
            if (clean == "." || clean == "..")
            {
                return "name contains '.' or '..' path segments";
            }

            if (clean.IndexOf(':') >= 0)
            {
                return "name contains ':' (would be parsed as pathid)";
            }

            // ТЗ v0.4.6 W15: EndsWith(" ") удалён — недостижим после clean = name.Trim()
            if (clean.EndsWith("."))
            {
                return "name must not end with '.'";
            }

            foreach (char ch in Path.GetInvalidFileNameChars())
            {
                if (clean.IndexOf(ch) >= 0)
                {
                    return "name contains invalid characters";
                }
            }

            // v0.4.4-fix #4: base до ПЕРВОЙ точки — GetFileNameWithoutExtension снимал
            // только последнее расширение ('CON.tar.gz' → 'CON.tar' и промахивался,
            // та же механика, что M-1 v0.4.3-патча для SanitizeProjectName)
            int firstDot = clean.IndexOf('.');
            string baseName = firstDot < 0 ? clean : clean.Substring(0, firstDot);
            if (ReservedWindowsNames.Contains(clean) || ReservedWindowsNames.Contains(baseName))
            {
                return "name is a reserved Windows device name";
            }

            if (clean.Length > BridgeConfig.MaxProjectNameLength)
            {
                return "name is too long (" + clean.Length + " > " + BridgeConfig.MaxProjectNameLength + ")";
            }

            return null;
        }

        /// <summary>
        /// Разрешение шаблона проекта (ТЗ v0.4.0 H2): голое имя ищется ТОЛЬКО в
        /// InstalledTemplatePath; путь с разделителями/корнем/«..» канонизируется
        /// (Path.GetFullPath) и обязан лежать внутри InstalledTemplatePath. Нарушение →
        /// null (вызывающий возвращает INVALID_ARGS), а не произвольный путь с диска.
        /// Пустой template — прежний дефолт (Road.zip / первый zip каталога).
        /// </summary>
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

            bool hasPath = template.IndexOf('\\') >= 0 || template.IndexOf('/') >= 0 ||
                Path.IsPathRooted(template) ||
                template.IndexOf("..", StringComparison.Ordinal) >= 0;

            // ТЗ v0.4.1 L-2 + v0.4.4 H-1: относительный путь с разделителями (например
            // sub/Road.zip) резолвится от InstalledTemplatePath, а не от cwd процесса;
            // контейнмент обязателен — ".." внутри template выйдет за папку.
            if (hasPath && !Path.IsPathRooted(template) && !string.IsNullOrEmpty(folder))
            {
                try
                {
                    // v0.4.4-fix #10: расширение '.zip' добавляется, если его нет
                    // ('sub/Road' → 'sub/Road.zip' внутри доверенного каталога)
                    string fromFolder = Path.GetFullPath(Path.Combine(folder, template));
                    if (File.Exists(fromFolder) && IsInsideDir(fromFolder, folder))
                    {
                        return fromFolder;
                    }

                    string fromFolderZip = fromFolder.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
                        ? fromFolder
                        : fromFolder + ".zip";
                    if (File.Exists(fromFolderZip) && IsInsideDir(fromFolderZip, folder))
                    {
                        return fromFolderZip;
                    }
                }
                catch
                {
                    return null;
                }

                // v0.4.4-fix #6: не проваливаться в Path.GetFullPath(template) от cwd —
                // folder-относительный путь, не разрешившийся внутри доверенного каталога,
                // возвращает null (cwd процесса недоверен)
                return null;
            }

            if (!hasPath)
            {
                string inFolder = Path.Combine(folder ?? string.Empty, template);
                if (File.Exists(inFolder))
                {
                    return Path.GetFullPath(inFolder);
                }

                string withExt = Path.Combine(folder ?? string.Empty, template + ".zip");
                if (File.Exists(withExt))
                {
                    return Path.GetFullPath(withExt);
                }

                // Голое имя не найдено в доверенном каталоге — наружу не ищем (H2).
                return null;
            }

            string canonical;
            try
            {
                canonical = Path.GetFullPath(template);
            }
            catch
            {
                return null;
            }

            if (File.Exists(canonical) && IsInsideDir(canonical, folder))
            {
                return canonical;
            }

            string withZip = canonical.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
                ? canonical
                : canonical + ".zip";
            if (File.Exists(withZip) && IsInsideDir(withZip, folder))
            {
                return withZip;
            }

            return null;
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

        // ---- v0.3.9/v0.4.0: работа с деревом открытого проекта ----
        // Перечисление — ModelProject.GetModelIds() (реестр моделей проекта), а не обход
        // GetChilds: контейнеры ProjectModel наполняются лениво из SoftReferences, у
        // свежесозданных/незагруженных папок GetChilds пуст (отчёт 31; наблюдение приёмки
        // v0.3.9 параллельной реализации, prior art — ProjectToolsBridge.cs 8858e3b).

        /// <summary>
        /// Активный проект как ModelProject: null, если проекта нет или он не модельный
        /// (дерево IProjectModel — то, с чем работают project_* tools).
        /// </summary>
        public static ModelProject GetActiveModelProject()
        {
            try
            {
                return ApplicationHost.Current != null
                    ? ApplicationHost.Current.ActiveProject as ModelProject
                    : null;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Все модели проекта из реестра GetModelIds(), кроме корневой. Порядок — как
        /// отдаёт реестр (устойчивый между вызовами в рамках сеанса).
        /// </summary>
        public static List<IProjectModel> GetRegistryModels(ModelProject project)
        {
            List<IProjectModel> models = new List<IProjectModel>();
            if (project == null)
            {
                return models;
            }

            try
            {
                foreach (KeyValuePair<string, IProjectModel> kv in project.GetModelIds())
                {
                    IProjectModel node = kv.Value;
                    if (node == null || node.Uri == null)
                    {
                        continue;
                    }

                    if (project.Model != null && ReferenceEquals(node, project.Model))
                    {
                        continue;
                    }

                    models.Add(node);
                }
            }
            catch (Exception ex)
            {
                BridgeLog.Warn("GetRegistryModels: GetModelIds failed: " + ex.Message);
            }

            return models;
        }

        /// <summary>
        /// База для дочерних узлов parent (строка URI без хвостового «/»): у корневой
        /// модели Uri — ФАЙЛ проекта (rbprojx), дети лежат в её DirectoryUri; у узлов-папок
        /// Uri — каталог, дети лежат в нём. ПРИНАДЛЕЖНОСТЬ — только ПРЯМЫЕ дети
        /// (BelongsToDirDirect, ТЗ v0.4.1 H-1): у корня DirectoryUri матчит и вложенных
        /// («…/Projects/Модели/ЦММ/Eg.sfcx» начинается с «…/Projects/») — без Direct-проверки
        /// M1 в корне возвращал вложенную папку как existing, а orphan-diff снимал всё дерево.
        /// </summary>
        public static string GetChildBaseDir(ModelProject project, IProjectModel parent)
        {
            URI baseUri;
            if (parent != null && (project == null || project.Model == null || !ReferenceEquals(parent, project.Model)))
            {
                baseUri = parent.Uri;
            }
            else
            {
                baseUri = project != null && project.Model != null && project.Model.Uri != null
                    ? project.Model.Uri.DirectoryUri
                    : null;
            }

            return baseUri == null ? null : baseUri.AsAbsoluteUri.TrimEnd('/');
        }

        /// <summary>
        /// Принадлежность узла каталогу (любой глубины): uri начинается с baseDirAbs + "/"
        /// (OrdinalIgnoreCase; «…/MCP-005121-b/…» не проходит префикс «…/MCP-005121/»).
        /// </summary>
        private static bool BelongsToDir(IProjectModel node, string baseDirAbs)
        {
            if (node == null || node.Uri == null || string.IsNullOrEmpty(baseDirAbs))
            {
                return false;
            }

            try
            {
                string uri = node.Uri.AsAbsoluteUri;
                return !string.IsNullOrEmpty(uri) &&
                    uri.StartsWith(baseDirAbs + "/", StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// ТЗ v0.4.5-fix M-64: ищет MessageException в цепочке исключений (ex,
        /// InnerException, ...) И в цепочке BaseType каждого — Robur оборачивает
        /// исключения [cmd]-методов в Exception0("Plugin executing exception: ..."),
        /// поэтому сам тип MessageException в ClassifyExecutionException недостижим.
        /// Сравнение по ИМЕНИ типа (Ordinal) — сборка хоста не референсится напрямую.
        /// </summary>
        public static bool TryFindMessageException(Exception ex, out Exception found)
        {
            for (Exception cur = ex; cur != null; cur = cur.InnerException)
            {
                for (Type t = cur.GetType(); t != null; t = t.BaseType)
                {
                    if (string.Equals(t.Name, "MessageException", StringComparison.Ordinal))
                    {
                        found = cur;
                        return true;
                    }
                }
            }
            found = null;
            return false;
        }

        /// <summary>
        /// ПРЯМОЙ ребёнок каталога (ТЗ v0.4.1 H-1): uri внутри baseDirAbs и остаток пути
        /// не содержит разделителей («Модели» — да, «Модели/ЦММ/Eg.sfcx» — нет).
        /// Для корня базой служит DirectoryUri проекта — без Direct-проверки матчились
        /// все узлы дерева на любом уровне.
        /// </summary>
        public static bool BelongsToDirDirect(IProjectModel node, string baseDirAbs)
        {
            if (!BelongsToDir(node, baseDirAbs))
            {
                return false;
            }

            try
            {
                // ТЗ v0.4.4 M-2: хвостовой '/' в URI папки давал rest = "Folder/" с '/'
                // → false; TrimEnd снимает хвостовые разделители.
                // v0.4.4-fix #2: rest пуст (uri папки == baseDir) — папка НЕ ребёнок самой
                // себе; раньше возвращала true и могла матчиться сама.
                string rest = node.Uri.AsAbsoluteUri.Substring(baseDirAbs.Length + 1).TrimEnd('/', '\\');
                if (rest.Length == 0)
                {
                    return false;
                }
                return rest.IndexOf('/') < 0 && rest.IndexOf('\\') < 0;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// pathid узла из реестра: ":"-цепочка относительных URI (":" + rel с "/"→":"),
        /// совместима с PluginCoreOps.FindModelPathId/FindModel. null, если относительный
        /// путь построить не удалось (узел вне каталога проекта).
        /// </summary>
        public static string RegistryPathId(IProjectModel node, URI projectDir)
        {
            if (node == null || node.Uri == null || projectDir == null)
            {
                return null;
            }

            try
            {
                string rel = node.Uri.GetRelativeUri(projectDir).AsAbsoluteUri;
                rel = rel.TrimEnd('/');   // ТЗ v0.4.1 L-1: папки с хвостовым "/" давали хвостовое ":"
                if (string.IsNullOrEmpty(rel))
                {
                    return null;
                }
                return ":" + rel.Replace('/', ':');
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// pathid узла для mkitem: PluginCoreOps.FindModelPathId с fallback на RegistryPathId
        /// (FindModelPathId идёт обходом GetChilds и у ленивых контейнеров возвращает null).
        /// </summary>
        public static string ResolvePathId(ModelProject project, IProjectModel node)
        {
            try
            {
                string pathid = PluginCoreOps.FindModelPathId(node);
                if (!string.IsNullOrEmpty(pathid))
                {
                    return pathid;
                }
            }
            catch
            {
            }

            URI projectDir = project != null && project.Model != null && project.Model.Uri != null
                ? project.Model.Uri.DirectoryUri
                : null;
            return RegistryPathId(node, projectDir);
        }

        /// <summary>
        /// Описание узла дерева для ответа: только примитивы (иначе санитайзер моста
        /// отдаст serializationStatus:"unsupported"). Имя — "getname", при недоступности —
        /// LastPathComponent. Каждый шаг в try/catch: NRE у GetChilds, обёртки Robur.
        /// registryModels/projectDir — контекст реестра (childCount/pathid считаются по
        /// реестру, а не по ленивому GetChilds).
        /// </summary>
        public static Dictionary<string, object> DescribeModel(
            IProjectModel node, ModelProject project, List<IProjectModel> registryModels, URI projectDir)
        {
            Dictionary<string, object> result = new Dictionary<string, object>();
            if (node == null)
            {
                return result;
            }

            try
            {
                result["modelType"] = node.ModelType;
            }
            catch (Exception ex)
            {
                BridgeLog.Warn("DescribeModel: ModelType failed: " + ex.Message);
            }

            string fileName = null;
            try
            {
                if (node.Uri != null)
                {
                    result["uri"] = node.Uri.AsAbsoluteUri;
                    URI parentUri = node.Uri.DirectoryUri;
                    if (parentUri != null)
                    {
                        result["parentUri"] = parentUri.AsAbsoluteUri;
                    }

                    fileName = node.Uri.LastPathComponent;
                }
            }
            catch (Exception ex)
            {
                BridgeLog.Warn("DescribeModel: Uri failed: " + ex.Message);
            }

            try
            {
                string pathid = null;
                try
                {
                    pathid = PluginCoreOps.FindModelPathId(node);
                }
                catch
                {
                }

                if (string.IsNullOrEmpty(pathid))
                {
                    pathid = RegistryPathId(node, projectDir);   // lazy-GetChilds fallback
                }

                if (pathid != null)
                {
                    result["pathid"] = pathid;
                }
            }
            catch (Exception ex)
            {
                BridgeLog.Warn("DescribeModel: pathid failed: " + ex.Message);
            }

            try
            {
                object nameObj = ApplicationHost.Current != null && ApplicationHost.Current.Plugins != null
                    ? ApplicationHost.Current.Plugins.Execute("getname", new object[] { node })
                    : null;
                string humanName = nameObj as string;
                result["name"] = string.IsNullOrEmpty(humanName) ? (fileName ?? string.Empty) : humanName;
            }
            catch (Exception ex)
            {
                BridgeLog.Warn("DescribeModel: getname failed: " + ex.Message);
                result["name"] = fileName ?? string.Empty;
            }

            // childCount — по реестру (дети с базой-каталогом этого узла); корень —
            // дети в каталоге проекта.
            try
            {
                string baseDirAbs = GetChildBaseDir(project, node);
                int count = 0;
                if (registryModels != null && !string.IsNullOrEmpty(baseDirAbs))
                {
                    foreach (IProjectModel m in registryModels)
                    {
                        if (BelongsToDirDirect(m, baseDirAbs))
                        {
                            count++;
                        }
                    }
                }

                result["childCount"] = count;
            }
            catch
            {
                result["childCount"] = 0;
            }

            if (project != null)
            {
                try
                {
                    result["opened"] = project.IsModelOpened(node);
                }
                catch
                {
                    result["opened"] = false;
                }
            }

            return result;
        }

        /// <summary>
        /// Поиск по имени среди моделей реестра — чистый seam для unit-тестов (ТЗ v0.4.0 H1).
        /// Имя сверяется с LastPathComponent и "getname" (OrdinalIgnoreCase).
        /// Возвращает null при 0 и при &gt;1 совпадениях (H1: неоднозначность должна
        /// доходить до вызывающего как ITEM_AMBIGUOUS); nameMatches — число совпадений.
        /// </summary>
        public static IProjectModel FindByName(IEnumerable<IProjectModel> models, string arg, out int nameMatches)
        {
            int matches = 0;
            IProjectModel match = null;
            if (models != null)
            {
                foreach (IProjectModel node in models)
                {
                    if (node == null)
                    {
                        continue;
                    }

                    bool matched = false;
                    try
                    {
                        string fileName = node.Uri != null ? node.Uri.LastPathComponent : null;
                        matched = string.Equals(fileName, arg, StringComparison.OrdinalIgnoreCase);
                    }
                    catch
                    {
                    }

                    if (!matched)
                    {
                        try
                        {
                            object nameObj = ApplicationHost.Current != null && ApplicationHost.Current.Plugins != null
                                ? ApplicationHost.Current.Plugins.Execute("getname", new object[] { node })
                                : null;
                            matched = string.Equals(nameObj as string, arg, StringComparison.OrdinalIgnoreCase);
                        }
                        catch
                        {
                        }
                    }

                    if (matched)
                    {
                        matches++;
                        if (match == null)
                        {
                            match = node;
                        }
                        // H1 (ТЗ v0.4.0): узел запоминается, но возврат — только при matches == 1;
                        // при matches > 1 возвращаем null, иначе ITEM_AMBIGUOUS у вызывающего
                        // недостижим (первый узел затирал сигнал неоднозначности).
                    }
                }
            }

            nameMatches = matches;
            return matches == 1 ? match : null;
        }

        /// <summary>
        /// Разрешение узла по pathid или точному имени.
        /// Аргумент с ":" трактуется как pathid: сначала PluginCoreOps.FindModel(project,
        /// pathid), при неудаче (lazy-GetChilds) — реестр по RegistryPathId. Без ":" —
        /// имя: точное совпадение по моделям реестра (FindByName). nameMatches — число
        /// совпадений по имени (&gt;1 → у вызывающего ITEM_AMBIGUOUS, результат null — H1).
        /// </summary>
        public static IProjectModel FindModelByPathidOrName(ModelProject project, string arg, out int nameMatches)
        {
            if (project == null || string.IsNullOrWhiteSpace(arg))
            {
                nameMatches = 0;
                return null;
            }

            if (arg.IndexOf(':') >= 0)
            {
                IProjectModel byPathid = PluginCoreOps.FindModel(project, arg);
                if (byPathid != null)
                {
                    nameMatches = 0;
                    return byPathid;
                }

                // Lazy-GetChilds: FindModel не прошёл по контейнерам — ищем в реестре
                // по RegistryPathId.
                URI projectDir = project.Model != null && project.Model.Uri != null
                    ? project.Model.Uri.DirectoryUri
                    : null;
                if (projectDir != null)
                {
                    foreach (IProjectModel node in GetRegistryModels(project))
                    {
                        string pid = RegistryPathId(node, projectDir);
                        if (pid != null && string.Equals(pid, arg, StringComparison.OrdinalIgnoreCase))
                        {
                            nameMatches = 0;
                            return node;
                        }
                    }
                }

                nameMatches = 0;
                return null;
            }

            return FindByName(GetRegistryModels(project), arg, out nameMatches);
        }

        /// <summary>
        /// Ребёнок parent по точному имени файла узла (по реестру моделей; baseDirAbs —
        /// GetChildBaseDir(parent)). expectedModelType (ТЗ v0.4.0 M1): если задан,
        /// совпадение по имени засчитывается только при равном ModelType — create_folder
        /// не вернёт не-папку как existing.
        /// </summary>
        public static IProjectModel FindChildByName(
            IEnumerable<IProjectModel> models, string baseDirAbs, string name, string expectedModelType)
        {
            if (models == null || string.IsNullOrEmpty(baseDirAbs) || string.IsNullOrEmpty(name))
            {
                return null;
            }

            foreach (IProjectModel child in models)
            {
                if (!BelongsToDirDirect(child, baseDirAbs))
                {
                    continue;
                }

                try
                {
                    if (!string.Equals(child.Uri.LastPathComponent, name, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (expectedModelType != null)
                    {
                        string childType = child.ModelType;
                        if (!string.Equals(childType, expectedModelType, StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }
                    }

                    return child;
                }
                catch
                {
                }
            }

            return null;
        }

        /// <summary>
        /// Снимок URI детей parent (по реестру, baseDirAbs = GetChildBaseDir) — база для
        /// diff-очистки сирот (ТЗ v0.4.0 M7/M8): закрывает окно «хост создал узел и бросил»
        /// без опоры на декомпиляцию. GetChilds не используется — ленив у контейнеров.
        /// </summary>
        public static List<string> SnapshotChildUris(IEnumerable<IProjectModel> models, string baseDirAbs)
        {
            List<string> uris = new List<string>();
            if (models == null || string.IsNullOrEmpty(baseDirAbs))
            {
                return uris;
            }

            foreach (IProjectModel child in models)
            {
                if (BelongsToDirDirect(child, baseDirAbs))
                {
                    try
                    {
                        uris.Add(child.Uri.AsAbsoluteUri);
                    }
                    catch
                    {
                    }
                }
            }

            return uris;
        }

        /// <summary>
        /// Удаление детей parent, появившихся после снимка (diff по реестру, OrdinalIgnoreCase).
        /// Ошибки удаления не глотаются молча — логируются в bridge.log.
        /// </summary>
        public static void RemoveNewChildren(
            IProjectModel parent, IEnumerable<IProjectModel> modelsAfter, string baseDirAbs, List<string> beforeUris)
        {
            if (parent == null || modelsAfter == null || string.IsNullOrEmpty(baseDirAbs) || beforeUris == null)
            {
                return;
            }

            HashSet<string> before = new HashSet<string>(beforeUris, StringComparer.OrdinalIgnoreCase);
            foreach (IProjectModel child in modelsAfter)
            {
                if (!BelongsToDirDirect(child, baseDirAbs))
                {
                    continue;
                }

                try
                {
                    string uri = child.Uri.AsAbsoluteUri;
                    if (!string.IsNullOrEmpty(uri) && !before.Contains(uri))
                    {
                        parent.Remove(child, false);
                        BridgeLog.Warn("orphan cleanup: removed new child " + uri);
                    }
                }
                catch (Exception ex)
                {
                    BridgeLog.Warn("orphan cleanup failed: " + ex.Message);
                }
            }
        }
    }
}
