// RoburMcpBridge — Module.cs (v0.4.6; ТЗ_039 + аудиты ТЗ v0.4.0/0.4.1/0.4.2)
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Topomatic.ApplicationPlatform;
using Topomatic.ApplicationPlatform.Core;
using Topomatic.ApplicationPlatform.Plugins;
using Topomatic.FoundationClasses;



namespace RoburMcpBridge
{
    internal partial class Module : PluginInitializator
    {
        static Module()
        {
            BridgeTrace.Write("Module .cctor");
        }

        public Module()
        {
            BridgeTrace.Write("Module .ctor");
        }

        public override void Initialize(PluginFactory factory)
        {
            BridgeTrace.Write("Module.Initialize begin");
            base.Initialize(factory);
            BridgeLog.Info("module initialized; pid=" + BridgeConfig.CurrentPid);
            BridgeTrace.Write("Module.Initialize before Start");
            // О5: сбой Start не должен ронять Initialize плагина
            try { BridgeServer.Start(); }
            catch (Exception ex) { BridgeLog.Error("Initialize", ex); }
            BridgeTrace.Write("Module.Initialize done");
        }

        [cmd("bridge_start")]
        public void BridgeStart()
        {
            BridgeTrace.Write("cmd bridge_start");
            BridgeServer.Start();
        }

        [cmd("bridge_status")]
        public string BridgeStatus()
        {
            BridgeTrace.Write("cmd bridge_status");
            return BridgeServer.State;
        }

        // ---- Проекты: открытие/создание без диалогов ----
        // Нужны потому, что мост теперь доступен на стартовой странице, когда
        // активного проекта ещё нет. Логика повторяет штатные команды Robur
        // ("openfile"/ApplicationHost.CreateProject), но без модальных окон.

        internal const string DefaultProjectAlias = "rbproj";

        [cmd("bridge_env")]
        public object BridgeEnv()
        {
            IApplicationHost host = ApplicationHost.Current;
            if (host == null)
            {
                throw new BridgeUnavailableException("application host is not available"); // ТЗ v0.4.6 W10
            }

            List<string> aliases = new List<string>();
            foreach (string alias in host.GetAvailableModelTypes())
            {
                aliases.Add(alias);
            }
            aliases.Sort(StringComparer.Ordinal);

            List<string> templates = new List<string>();
            string templateFolder = ProjectArgs.ToFilePath(host.InstalledTemplatePath);
            if (!string.IsNullOrEmpty(templateFolder) && Directory.Exists(templateFolder))
            {
                foreach (string file in Directory.GetFiles(templateFolder, "*.zip"))
                {
                    templates.Add(Path.GetFileName(file));
                }
                templates.Sort(StringComparer.OrdinalIgnoreCase);
            }

            return new Dictionary<string, object>
            {
                { "status", "ok" },
                // ТЗ v0.4.1 M-4: конвенция подпапки проекта (коррекция 3.6)
                { "projectFolderConvention", "<folder>/<name>/<name>.rbprojx" },
                { "projectNameSanitized", true },
                { "defaultProjectDirectory", host.DefaultProjectDirectory },
                { "userDocumentsDirectory", host.UserDocumentsDirectory },
                { "installedTemplatePath", host.InstalledTemplatePath },
                { "userTemplatesPath", host.UserTemplatesPath },
                { "myExportedTemplatesPath", host.MyExportedTemplatesPath },
                { "templates", templates },
                { "aliases", aliases }
            };
        }

        [cmd("bridge_project_open")]
        public object ProjectOpen(object[] args)
        {
            try
            {
                return OpenProjectCore(args);
            }
            catch (Exception ex)
            {
                BridgeLog.Warn("bridge_project_open failed: " + ex);
                throw;
            }
        }

        private object OpenProjectCore(object[] args)
        {
            string path = ProjectArgs.At(args, 0);
            if (string.IsNullOrWhiteSpace(path))
            {
                // ТЗ v0.4.0 L4: входные ошибки project_* — структурированный INVALID_ARGS,
                // не ArgumentException (тот дал бы PLUGIN_EXECUTION_FAILED от обёртки Robur).
                return ProjectArgs.ProjectError("INVALID_ARGS", "path is required");
            }

            string fullPath;
            try
            {
                fullPath = Path.GetFullPath(ProjectArgs.NormalizeClientPath(path));
            }
            catch (Exception ex)
            {
                return ProjectArgs.ProjectError("INVALID_ARGS", "invalid path: " + ex.Message);
            }

            if (!File.Exists(fullPath))
            {
                // Бонус: точный код вместо throw — Robur обернул бы исключение в обфусцированную
                // обёртку, и мост вернул бы INTERNAL_ERROR (см. отчёт 21)
                return ProjectArgs.ProjectError("PROJECT_NOT_FOUND", "project file not found: " + fullPath);
            }

            IApplicationHost host = ApplicationHost.Current;
            if (host == null || host.Plugins == null)
            {
                throw new BridgeUnavailableException("application host is not available"); // ТЗ v0.4.6 W10
            }

            ProjectTypeInfo info = host.GetProjectInfo(DefaultProjectAlias);
            if (info != null && !info.IsMatchExtension(Path.GetExtension(fullPath)))
            {
                return ProjectArgs.ProjectError(
                    "INVALID_ARGS", "unsupported project extension: " + Path.GetExtension(fullPath));
            }

            // ТЗ v0.4.0 M3: trust-check как в CreateProjectCore — открытие из %TEMP%/Downloads
            // вне доверенных хранилищ отклоняется до openfile.
            string locationUri = ProjectArgs.ToLocalUri(fullPath);
            if (string.IsNullOrEmpty(locationUri) ||
                locationUri.IndexOf("local://", StringComparison.Ordinal) != 0 ||
                !Topomatic.ApplicationPlatform.Core.FileManager.HasDrive(
                    new Topomatic.FoundationClasses.URI(locationUri)))
            {
                return ProjectArgs.ProjectError(
                    "PROJECT_NOT_TRUSTED",
                    "project file is outside trusted storages: " + fullPath +
                    " — add the folder as a storage (Сервис → Настройка → Файлы) or move the project");
            }

            Project project = host.Plugins.Execute("openfile", new object[] { locationUri }) as Project;
            if (project == null)
            {
                // ТЗ v0.4.0 M4: null от openfile — не «ok, opened:false», а точный код.
                return ProjectArgs.ProjectError(
                    "PROJECT_OPEN_FAILED", "openfile returned null for: " + fullPath);
            }
            return ProjectArgs.Describe(project);
        }

        [cmd("bridge_project_create")]
        public object ProjectCreate(object[] args)
        {
            try
            {
                return CreateProjectCore(args);
            }
            catch (Exception ex)
            {
                BridgeLog.Warn("bridge_project_create failed: " + ex);
                throw;
            }
        }

        private object CreateProjectCore(object[] args)
        {
            string name = ProjectArgs.At(args, 0);
            string folder = ProjectArgs.At(args, 1);
            string alias = ProjectArgs.At(args, 2) ?? DefaultProjectAlias;
            string template = ProjectArgs.At(args, 3);

            if (string.IsNullOrWhiteSpace(name))
            {
                // ТЗ v0.4.0 L4: входная ошибка — INVALID_ARGS, не ArgumentException
                return ProjectArgs.ProjectError("INVALID_ARGS", "name is required");
            }

            // ТЗ v0.4.1 H-4: санитизация имени проекта (имя = и подпапка, и файл проекта).
            // Сегменты "."/".." и зарезервированные имена Windows → INVALID_ARGS; недопустимые
            // символы → «_»; хвостовые точки/пробелы → «_» (Windows отбрасывает → коллизия).
            string sanitizedName;
            string sanitizeError = ProjectArgs.SanitizeProjectName(
                name, BridgeConfig.MaxProjectNameLength, out sanitizedName);
            if (sanitizeError != null)
            {
                return ProjectArgs.ProjectError("INVALID_ARGS", sanitizeError);
            }
            bool nameChanged = !string.Equals(sanitizedName, name.Trim(), StringComparison.Ordinal);

            IApplicationHost host = ApplicationHost.Current;
            if (host == null)
            {
                throw new BridgeUnavailableException("application host is not available"); // ТЗ v0.4.6 W10
            }

            ProjectTypeInfo info = host.GetProjectInfo(alias);
            if (info == null)
            {
                return ProjectArgs.ProjectError("INVALID_ARGS", "unknown project type: " + alias);
            }

            if (string.IsNullOrWhiteSpace(folder))
            {
                folder = host.DefaultProjectDirectory;
            }

            // ТЗ v0.4.4 L-8: null/пустой DefaultProjectDirectory — Path.GetFullPath(null+…)
            // бросил бы ArgumentException до наших структурированных кодов
            if (string.IsNullOrWhiteSpace(folder))
            {
                return ProjectArgs.ProjectError(
                    "BRIDGE_UNAVAILABLE", "default project directory is not configured");
            }

            // Шаблон обязателен: путь CreateProject(null, ...) (пустой проект)
            // падает NRE внутри ModelProject.OnInitializeEmpty (iprojectModel_0.Uri == null).
            // ТЗ v0.4.0 H2: ResolveTemplate возвращает null для путей вне InstalledTemplatePath
            // («..», абсолютные пути, диск) — это входная ошибка INVALID_ARGS.
            string templatePath = ProjectArgs.ResolveTemplate(template, host.InstalledTemplatePath);
            if (string.IsNullOrWhiteSpace(templatePath))
            {
                return ProjectArgs.ProjectError(
                    "INVALID_ARGS",
                    "template not found or outside the installed template path: " + template +
                    " — pass a bare template name (e.g. Road.zip) or a path inside InstalledTemplatePath (see bridge_env)");
            }
            if (!File.Exists(templatePath))
            {
                // Бонус: точный код вместо throw (Robur обернул бы в обфусцированную обёртку)
                return ProjectArgs.ProjectError("PROJECT_NOT_FOUND", "project template not found: " + templatePath);
            }

            // ТЗ v0.4.2 (live-находка): клиент может прислать удвоенные бэкслеши —
            // net48 Path.GetFullPath на них бросает ArgumentException. Нормализуем и
            // оборачиваем: входная ошибка → INVALID_ARGS, не PLUGIN_EXECUTION_FAILED.
            string folderPath = ProjectArgs.NormalizeClientPath(ProjectArgs.ToFilePath(folder));
            string fullFolder;
            try
            {
                fullFolder = Path.GetFullPath(folderPath);
            }
            catch (Exception ex)
            {
                return ProjectArgs.ProjectError(
                    "INVALID_ARGS", "invalid folder path: " + folderPath + " (" + ex.Message + ")");
            }
            string targetDirAbs = fullFolder;   // база containment (ТЗ v0.4.1 H-4)

            // Коррекция 3.6 (пользователь, v0.4.0) + ТЗ v0.4.1: проект создаётся в ПОДПАПКЕ
            // с (санитизированным) именем проекта — <folder>/<name>/<name>.rbprojx — чтобы
            // файлы проектов не смешивались в общем каталоге. Если пользователь уже указал
            // папку, оканчивающуюся на имя проекта, — дубля нет.
            string fullFolderTail = fullFolder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (!string.Equals(Path.GetFileName(fullFolderTail), sanitizedName, StringComparison.OrdinalIgnoreCase))
            {
                fullFolder = Path.Combine(fullFolder, sanitizedName);
            }

            // ТЗ v0.4.1 H-4 + v0.4.2 H-2: containment — <folder>/<sanitizedName> внутри
            // <folder> ИЛИ равен ему (сценарий 3.6: folder уже оканчивается на имя проекта;
            // строгий IsInsideDir ломал этот случай — равенство легально).
            if (!ProjectArgs.IsInsideDirOrEqual(fullFolder, targetDirAbs))
            {
                return ProjectArgs.ProjectError(
                    "INVALID_ARGS",
                    "project folder escapes the target directory: " + fullFolder);
            }

            // ТЗ v0.4.1 H-5: net48 — long path не гарантирован; проверяем путь до .rbprojx
            // (запас на config/, Модели/ и ~backup неявно входит в лимит 200).
            string projectFilePath = Path.Combine(fullFolder, sanitizedName + ".rbprojx");
            if (projectFilePath.Length > BridgeConfig.MaxProjectPathLength)
            {
                return ProjectArgs.ProjectError(
                    "PATH_TOO_LONG",
                    "project path is too long (" + projectFilePath.Length + " > " +
                    BridgeConfig.MaxProjectPathLength + "): " + projectFilePath);
            }

            // v0.3.5 (п.6): папка вне доверенных хранилищ → reject сразу, без ожидания и
            // без побочных эффектов. CreateProject из недоверенного места (например %TEMP%)
            // не возвращает управление 156–515 с (окно ленты Form2 — PROTOCOL.md, отчёт 20).
            // Доверенные корни — через API Robur (FileManager.HasDrive: префикс-сверка
            // local:/// URI с зарегистрированными хранилищами); ключ реестра Drives
            // не хардкодим. Преобразование в local:/// — тем же кодом, что ProjectArgs.ToLocalUri.
            // Проверка — по финальному пути (с подпапкой проекта).
            string locationUri = ProjectArgs.ToLocalUri(fullFolder);
            if (string.IsNullOrEmpty(locationUri) ||
                locationUri.IndexOf("local://", StringComparison.Ordinal) != 0)
            {
                return ProjectArgs.ProjectError(
                    "PROJECT_NOT_TRUSTED",
                    "cannot convert project folder to local:/// URI: " + fullFolder);
            }

            if (!Topomatic.ApplicationPlatform.Core.FileManager.HasDrive(
                    new Topomatic.FoundationClasses.URI(locationUri)))
            {
                return ProjectArgs.ProjectError(
                    "PROJECT_NOT_TRUSTED",
                    "project folder is outside trusted storages: " + fullFolder +
                    " — use the default project directory or add the folder as a storage (Сервис → Настройка → Файлы)");
            }

            // ТЗ v0.4.1 M-8: существующая НЕПУСТАЯ подпапка → PROJECT_FOLDER_CONFLICT
            // (CreateProject создал бы проект внутри с мусором; повтор после
            // TIMED_OUT_RUNNING не затирает неполный проект). Пустая существующая — ок.
            bool folderExisted = Directory.Exists(fullFolder);
            if (folderExisted && Directory.GetFileSystemEntries(fullFolder).Length > 0)
            {
                return ProjectArgs.ProjectError(
                    "PROJECT_FOLDER_CONFLICT",
                    "project folder exists and is not empty: " + fullFolder +
                    " — choose another name or clean the folder (incomplete project after a timeout?)");
            }

            if (!folderExisted)
            {
                // ТЗ v0.4.3 L-2: сбой ФС — точный код PROJECT_CREATE_FAILED вместо
                // PLUGIN_EXECUTION_FAILED без деталей.
                try
                {
                    Directory.CreateDirectory(fullFolder);
                }
                catch (Exception ex)
                {
                    return ProjectArgs.ProjectError(
                        "PROJECT_CREATE_FAILED",
                        "cannot create project folder: " + fullFolder + " (" + ex.Message + ")");
                }
            }

            Stopwatch watch = Stopwatch.StartNew();
            Project project = host.CreateProject(templatePath, sanitizedName, locationUri, alias, false);
            watch.Stop();
            BridgeLog.Info("bridge_project_create: CreateProject took " + watch.ElapsedMilliseconds + " ms");
            if (project == null)
            {
                // ТЗ v0.4.0 M4: null от CreateProject — не «ok, opened:false», а точный код.
                return ProjectArgs.ProjectError(
                    "PROJECT_CREATE_FAILED", "CreateProject returned null for: " + sanitizedName);
            }

            // ТЗ v0.4.1 M-5: прозрачный ответ create (3.6) — конвенция подпапки, санитизация,
            // ожидаемый путь бэкапа Robur (<папка проекта>.~backup рядом с ней).
            Dictionary<string, object> result = ProjectArgs.Describe(project);
            result["requestedName"] = name.Trim();
            result["sanitizedName"] = sanitizedName;
            result["nameChanged"] = nameChanged;
            result["projectFolder"] = fullFolder;
            result["folderExisted"] = folderExisted;
            // ТЗ v0.4.2 M-1: бэкап — сиблинг ФАКТИЧЕСКОЙ папки проекта (fullFolder),
            // а не fullFolderTail (без подпапки — путь выходил на уровень выше)
            result["backupPath"] = Path.Combine(
                Path.GetDirectoryName(fullFolder) ?? string.Empty,
                Path.GetFileName(fullFolder) + ".~backup");
            return result;
        }

        // ---- v0.3.9: project_* tools — структура открытого проекта (ТЗ_039 §2) ----
        // Все команды работают с активным проектом (открытие/создание — bridge_project_open/
        // bridge_project_create). Ошибки — возврат ProjectArgs.ProjectError: Robur оборачивает
        // исключения [cmd]-методов в обфусцированную обёртку, и мост дал бы INTERNAL_ERROR
        // без деталей (отчёт 21). Возврат — только примитивы (санитайзер моста).

        /// <summary>Белый список типов create_model: dtm и application/dwg — оба проверены
        /// живой приёмкой v0.4.0 с расширением документа (SurfaceIO SurfaceWriter.cs:44 для dtm;
        /// эксперимент «Проба.dwp»/«Проба.sfcx» — отчёт 31 §3). Расширения формата: mkitem
        /// дописывает расширение только к сгенерированным им именам (Eg.sfcx, Ось.roadx,
        /// 1.dwp), кастомное имя берёт дословно — без расширения узел остаётся без документа
        /// (инвалид). Мост дописывает расширение сам (ModelDocumentExtension).</summary>
        private static readonly HashSet<string> AllowedFixedModelTypes =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "dtm", "application/dwg" };

        /// <summary>Расширение документа модели: при создании имя без расширения получает
        /// расширение формата — иначе mkitem создаёт узел без документа (найдено на dwg).</summary>
        private static readonly Dictionary<string, string> ModelDocumentExtension =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "dtm", ".sfcx" },
                { "application/dwg", ".dwp" },
            };

        [cmd("bridge_project_get_active")]
        public object ProjectGetActive(object[] args)
        {
            try
            {
                return ProjectGetActiveCore(args);
            }
            catch (Exception ex)
            {
                BridgeLog.Warn("bridge_project_get_active failed: " + ex);
                throw;
            }
        }

        private object ProjectGetActiveCore(object[] args)
        {
            IApplicationHost host = ApplicationHost.Current;
            if (host == null)
            {
                throw new BridgeUnavailableException("application host is not available"); // ТЗ v0.4.6 W10
            }

            Project project = host.ActiveProject;
            Dictionary<string, object> result = ProjectArgs.Describe(project);
            ModelProject modelProject = project as ModelProject;
            if (modelProject != null)
            {
                try
                {
                    result["modified"] = modelProject.Modified;
                }
                catch (Exception ex)
                {
                    BridgeLog.Warn("bridge_project_get_active: Modified failed: " + ex.Message);
                }

                try
                {
                    if (modelProject.Model != null)
                    {
                        result["modelType"] = modelProject.Model.ModelType;
                    }
                }
                catch (Exception ex)
                {
                    BridgeLog.Warn("bridge_project_get_active: root ModelType failed: " + ex.Message);
                }
            }

            return result;
        }

        [cmd("bridge_project_list_models")]
        public object ProjectListModels(object[] args)
        {
            try
            {
                return ProjectListModelsCore(args);
            }
            catch (Exception ex)
            {
                BridgeLog.Warn("bridge_project_list_models failed: " + ex);
                throw;
            }
        }

        private object ProjectListModelsCore(object[] args)
        {
            ModelProject project = ProjectArgs.GetActiveModelProject();
            if (project == null)
            {
                return ProjectArgs.ProjectError(
                    "PROJECT_NOT_OPENED",
                    "no open model project — open or create a project first (bridge_project_open / bridge_project_create)");
            }

            string filter = ProjectArgs.At(args, 0);
            if (string.IsNullOrWhiteSpace(filter))
            {
                filter = null;
            }

            // ТЗ v0.4.0: перечисление по реестру GetModelIds() — GetChilds контейнеров
            // наполняется лениво и у свежих папок пуст (отчёт 31).
            List<IProjectModel> registry = ProjectArgs.GetRegistryModels(project);
            URI projectDir = project.Model != null && project.Model.Uri != null
                ? project.Model.Uri.DirectoryUri
                : null;

            List<IProjectModel> all = new List<IProjectModel>();
            // ТЗ v0.4.6 W11: project.Model может быть null (проект без корневой модели) —
            // null добавлял пустой словарь {childCount: 0, opened: false} и завышал total
            if (project.Model != null)
            {
                all.Add(project.Model);
            }
            all.AddRange(registry);

            List<Dictionary<string, object>> models = new List<Dictionary<string, object>>();
            foreach (IProjectModel node in all)
            {
                string modelType = null;
                try
                {
                    modelType = node != null ? node.ModelType : null;
                }
                catch (Exception ex)
                {
                    BridgeLog.Warn("bridge_project_list_models: ModelType failed: " + ex.Message);
                }

                if (filter == null || string.Equals(modelType, filter, StringComparison.OrdinalIgnoreCase))
                {
                    models.Add(ProjectArgs.DescribeModel(node, project, registry, projectDir));
                }
            }

            int total = all.Count;

            return new Dictionary<string, object>
            {
                { "status", "ok" },
                { "total", total },          // все узлы дерева
                { "count", models.Count },   // после фильтра
                { "filter", filter ?? string.Empty },
                { "models", models }
            };
        }

        [cmd("bridge_project_activate_item")]
        public object ProjectActivateItem(object[] args)
        {
            try
            {
                return ProjectActivateItemCore(args);
            }
            catch (Exception ex)
            {
                BridgeLog.Warn("bridge_project_activate_item failed: " + ex);
                throw;
            }
        }

        private object ProjectActivateItemCore(object[] args)
        {
            ModelProject project = ProjectArgs.GetActiveModelProject();
            if (project == null)
            {
                return ProjectArgs.ProjectError(
                    "PROJECT_NOT_OPENED",
                    "no open model project — open or create a project first (bridge_project_open / bridge_project_create)");
            }

            IApplicationHost host = ApplicationHost.Current;
            if (host == null || host.Plugins == null)
            {
                throw new BridgeUnavailableException("application host is not available"); // ТЗ v0.4.6 W10
            }

            string arg = ProjectArgs.At(args, 0);
            if (string.IsNullOrWhiteSpace(arg))
            {
                // ТЗ v0.4.0 L4: входная ошибка — INVALID_ARGS, не ArgumentException
                return ProjectArgs.ProjectError("INVALID_ARGS", "pathid or name is required");
            }

            int matches;
            IProjectModel node = ProjectArgs.FindModelByPathidOrName(project, arg, out matches);
            if (node == null)
            {
                // ТЗ v0.4.0 H1: ветка достижима — FindModelByPathidOrName возвращает null
                // при matches > 1 (раньше первый узел затирал сигнал неоднозначности).
                return matches > 1
                    ? ProjectArgs.ProjectError(
                        "ITEM_AMBIGUOUS",
                        "several project items match name: " + arg + " (" + matches +
                        ") — use pathid from bridge_project_list_models")
                    : ProjectArgs.ProjectError("ITEM_NOT_FOUND", "project item not found: " + arg);
            }

            List<IProjectModel> registry = ProjectArgs.GetRegistryModels(project);
            URI projectDir = project.Model != null && project.Model.Uri != null
                ? project.Model.Uri.DirectoryUri
                : null;
            Dictionary<string, object> model = ProjectArgs.DescribeModel(node, project, registry, projectDir);

            // Активация — по механике эталонного robur-mcp (ProjectTools.ActivateProjectItem,
            // репо konstant16-Z/robur-mcp): у план-моделей и у документных (чертежей) она РАЗНАЯ.
            // 1) Прямое открытие, если модель ещё не открыта — создаёт окно редактора
            //    (Execute("open") для чертежей возвращает null — потому не используется).
            bool newlyOpened = false;
            try
            {
                if (!project.IsModelOpened(node))
                {
                    project.OpenModel(node);
                    newlyOpened = true;
                }
            }
            catch (Exception ex)
            {
                BridgeLog.Warn("bridge_project_activate_item: OpenModel failed: " + ex.Message);
                return ProjectArgs.ProjectError(
                    "ACTIVATE_FAILED", "OpenModel failed for: " + arg + " (" + ex.Message + ")");
            }

            // 2) Каноническая активация план-слоя — платформенная команда activate (клик по
            //    модели в дереве): PlanModelEditor.Activate ставит ActiveLayer план-окна в
            //    слой этой модели; именно активный слой читает ActiveAlignmentReciver
            //    (PlanModelEditor.FindActiveModel). Простое открытие и Activate() окна слой
            //    не переключают. Для документных моделей (чертежи) вернёт false — не ошибка.
            bool planLayerActivated = false;
            try
            {
                if (host.Plugins.Execute("activate", new object[] { node }) is bool ok && ok)
                {
                    planLayerActivated = true;
                }
            }
            catch (Exception ex)
            {
                BridgeLog.Warn("bridge_project_activate_item: activate not applied: " + ex.Message);
            }

            // 3) Модели без план-редактора (чертежи и прочие документные): окно модели
            //    активируем напрямую. IEditorResult окно не раскрывает, но конкретный
            //    EditorResult (DocumentModelEditor.EditorResult) несёт Window — достаём
            //    рефлексией и выводим окно на передний план.
            bool editorWindowActivated = false;
            if (!planLayerActivated)
            {
                try
                {
                    object editorResult = project.OpenModel(node);
                    object window = editorResult != null
                        ? editorResult.GetType().GetProperty("Window")?.GetValue(editorResult)
                        : null;
                    if (window != null)
                    {
                        window.GetType().GetMethod("Activate", Type.EmptyTypes)?.Invoke(window, null);
                        editorWindowActivated = true;
                    }
                }
                catch (Exception ex)
                {
                    BridgeLog.Warn("bridge_project_activate_item: editor window not activated: " + ex.Message);
                }
            }

            bool activated = planLayerActivated || editorWindowActivated;
            string via = planLayerActivated ? "plan-layer" : (editorWindowActivated ? "editor-window" : "opened");

            // ТЗ v0.4.2 L-5: newlyOpened — «открыли сейчас»; isOpen — фактическое состояние
            // после активации (проверка по IsModelOpened).
            bool isOpen = false;
            try
            {
                isOpen = project.IsModelOpened(node);
            }
            catch
            {
                isOpen = newlyOpened;
            }

            // ТЗ v0.4.4 L-19: ни план-слой, ни окно редактора не подтвердили активацию —
            // ACTIVATE_FAILED по действующему контракту PROTOCOL.md (M5), а не ok с
            // via: "opened" (модель может быть открыта, но активация не подтвердилась).
            if (!activated)
            {
                return ProjectArgs.ProjectError(
                    "ACTIVATE_FAILED",
                    "activation was not confirmed for: " + arg +
                    " (newlyOpened=" + newlyOpened + ", isOpen=" + isOpen + ")");
            }

            return new Dictionary<string, object>
            {
                { "status", "ok" },
                { "activated", activated },
                { "via", via },
                { "newlyOpened", newlyOpened },
                { "isOpen", isOpen },
                { "planLayerActivated", planLayerActivated },
                { "editorWindowActivated", editorWindowActivated },
                { "model", model }
            };
        }

        [cmd("bridge_project_close")]
        public object ProjectClose(object[] args)
        {
            try
            {
                return ProjectCloseCore(args);
            }
            catch (Exception ex)
            {
                BridgeLog.Warn("bridge_project_close failed: " + ex);
                throw;
            }
        }

        private object ProjectCloseCore(object[] args)
        {
            // Коррекция (пользователь, v0.4.3): закрывать ВСЕ открытые проекты, а не только
            // активный — каждый bridge_project_create/open оставляет прежний открытым, и
            // после close «весело»: два проекта в UI. Без участия человека, по умолчанию —
            // СОХРАНИТЬ: Modified → Save() до закрытия (CanClose проходит без диалога).
            IApplicationHost host = ApplicationHost.Current;
            if (host == null || host.ProjectList == null)
            {
                // ТЗ v0.4.4 H-2: BridgeUnavailableException при host == null
                throw new BridgeUnavailableException("application host is not available");
            }

            // Снимок открытых проектов: закрытие мутирует ProjectList — итерируем копию
            List<Project> open = new List<Project>();
            try
            {
                foreach (Project p in host.ProjectList)
                {
                    if (p != null)
                    {
                        open.Add(p);
                    }
                }
            }
            catch (Exception ex)
            {
                BridgeLog.Warn("bridge_project_close: ProjectList enumeration failed: " + ex.Message);
                return ProjectArgs.ProjectError(
                    "PROJECT_CLOSE_FAILED", "cannot enumerate open projects: " + ex.Message);
            }

            return CloseProjectsCore(open);
        }

        /// <summary>
        /// ТЗ v0.4.4 H-2: логика close-all вынесена из ProjectCloseCore для unit-тестирования
        /// вне процесса Robur (FakeModelProject : ModelProject + FakeHost : IApplicationHost —
        /// ctor Project(string) требует ApplicationHost.CreateProjectImp).
        /// </summary>
        internal static Dictionary<string, object> CloseProjectsCore(IEnumerable<Project> openProjects)
        {
            List<Project> snapshot = openProjects != null
                ? openProjects.Where(p => p != null).ToList()
                : new List<Project>();

            if (snapshot.Count == 0)
            {
                return ProjectArgs.ProjectError(
                    "PROJECT_NOT_OPENED",
                    "no open projects — nothing to close (bridge_project_open / bridge_project_create)");
            }

            List<Dictionary<string, object>> projects = new List<Dictionary<string, object>>();
            int closedCount = 0;
            int savedCount = 0;
            int failedCount = 0;
            Stopwatch watch = Stopwatch.StartNew();

            foreach (Project p in snapshot)
            {
                string alias = null;
                string uri = null;
                try
                {
                    alias = p.Alias;
                    uri = p.TargetProjectUri != null ? p.TargetProjectUri.AsAbsoluteUri : null;
                }
                catch
                {
                }

                var entry = new Dictionary<string, object>
                {
                    { "alias", alias ?? string.Empty },
                    { "uri", uri ?? string.Empty }
                };

                bool hadChanges = false;
                // Modified/Save — только на ModelProject (на базовом Project их нет)
                ModelProject mp = p as ModelProject;
                if (mp != null)
                {
                    try
                    {
                        hadChanges = mp.Modified;
                    }
                    catch
                    {
                    }
                }

                // ТЗ v0.4.3 Правка A: non-ModelProject не закрываем — нет безопасного
                // save-пути (base Project.CanClose() => true, Class285.Close() закрывает
                // без сохранения — декомпиляция Topomatic.Robur).
                if (mp == null)
                {
                    entry["hadChanges"] = false;
                    entry["savedModels"] = 0;
                    entry["saved"] = false;
                    entry["closed"] = false;
                    entry["error"] = "non-ModelProject is not closed by bridge_project_close (no safe save path)";
                    projects.Add(entry);
                    failedCount++;
                    continue;
                }

                // Уровень МОДЕЛЕЙ — ПЕРВЫМ (ТЗ-порядок: модели, затем project.Save()).
                // Project.Save() сохраняет только locked-write/local модели — произвольные
                // изменённые модели при Close() получают SaveRequest-диалог (наблюдение
                // пользователя: 2 запроса на сохранение). По умолчанию (v0.4.3) — сохранить
                // каждую изменённую модель до закрытия. node.Save(false) — асинхронный
                // IAsyncResult; завершение ожидаем через project.Save() ниже.
                int savedModels = 0;
                bool modelSaveFailed = false;
                string modelSaveError = null;
                try
                {
                    foreach (IProjectModel node in ProjectArgs.GetRegistryModels(mp))
                    {
                        bool nodeModified = false;
                        try
                        {
                            nodeModified = node.Modified;
                        }
                        catch
                        {
                        }

                        if (!nodeModified)
                        {
                            continue;
                        }

                        try
                        {
                            node.Save(false);
                            savedModels++;
                            BridgeLog.Info("bridge_project_close: modified model saved: " +
                                (node.Uri != null ? node.Uri.AsAbsoluteUri : "?"));
                        }
                        catch (Exception ex)
                        {
                            // ТЗ v0.4.4 H-2: сбой сохранения модели — НЕ доходим до Close()
                            // (SaveRequest-диалог/потеря данных при закрытии)
                            modelSaveFailed = true;
                            modelSaveError = ex.Message;
                            break;
                        }
                    }
                }
                catch (Exception ex)
                {
                    BridgeLog.Warn("bridge_project_close: model walk failed: " + ex.Message);
                }

                // ТЗ v0.4.4 H-2: anyChanges фиксируется ДО веток continue
                bool anyChanges = hadChanges || savedModels > 0 || modelSaveFailed;
                entry["hadChanges"] = anyChanges;
                // v0.4.4-fix #1: savedModels в каждой записи (иначе у не-закрытых проектов
                // поле отсутствует, а у закрытых было только в части веток)
                entry["savedModels"] = savedModels;

                if (modelSaveFailed)
                {
                    entry["saved"] = false;
                    entry["closed"] = false;
                    entry["error"] = "SAVE_FAILED: " + modelSaveError;
                    projects.Add(entry);
                    failedCount++;
                    continue;
                }

                if (anyChanges)
                {
                    // ПОСЛЕДНИМ: project.Save() ставит Modified=false — Close()/SaveRequest
                    // проходит молча (Модели уже сохранены выше)
                    try
                    {
                        // ТЗ v0.4.3 Правка B: проверка возврата Save() (в 16.0.62.12 —
                        // true или бросает; защита от false — контракт ProjectSaveCore L2)
                        if (!mp.Save())
                        {
                            entry["saved"] = false;
                            entry["closed"] = false;
                            entry["error"] = "Save() returned false";
                            projects.Add(entry);
                            failedCount++;
                            continue;
                        }
                        savedCount++;
                        entry["saved"] = true;
                    }
                    catch (Exception ex)
                    {
                        BridgeLog.Warn("bridge_project_close: Save failed for " + uri + ": " + ex.Message);
                        // Сбой сохранения — проект НЕ закрываем (данные важнее)
                        entry["saved"] = false;
                        entry["closed"] = false;
                        entry["error"] = "save failed: " + ex.Message;
                        projects.Add(entry);
                        failedCount++;
                        continue;
                    }
                }
                else
                {
                    entry["saved"] = false;
                }

                try
                {
                    if (p.Close())
                    {
                        closedCount++;
                        entry["closed"] = true;
                    }
                    else
                    {
                        entry["closed"] = false;
                        entry["error"] = "Close() returned false";
                        failedCount++;
                    }
                }
                catch (Exception ex)
                {
                    BridgeLog.Warn("bridge_project_close: Close failed for " + uri + ": " + ex.Message);
                    entry["closed"] = false;
                    entry["error"] = ex.Message;
                    failedCount++;
                }

                // ТЗ v0.4.4 H-2: ровно один projects.Add в конце итерации
                projects.Add(entry);
            }

            watch.Stop();
            BridgeLog.Info("bridge_project_close: closed " + closedCount + "/" + snapshot.Count +
                " (saved " + savedCount + ", failed " + failedCount + ") in " +
                watch.ElapsedMilliseconds + " ms");

            return new Dictionary<string, object>
            {
                { "status", "ok" },
                { "closed", closedCount },
                { "saved", savedCount },
                { "failed", failedCount },
                { "total", snapshot.Count },
                { "projects", projects }
            };
        }

        [cmd("bridge_project_save")]
        public object ProjectSave(object[] args)
        {
            try
            {
                return ProjectSaveCore(args);
            }
            catch (Exception ex)
            {
                BridgeLog.Warn("bridge_project_save failed: " + ex);
                throw;
            }
        }

        private object ProjectSaveCore(object[] args)
        {
            ModelProject project = ProjectArgs.GetActiveModelProject();
            if (project == null)
            {
                return ProjectArgs.ProjectError(
                    "PROJECT_NOT_OPENED",
                    "no open model project — open or create a project first (bridge_project_open / bridge_project_create)");
            }

            // ModelProject.Save() возвращает true либо бросает: NotImplementedException для
            // Temporary-проектов, прочее — при сбое записи (ModelProject.cs:920-940, отчёт 30).
            // ТЗ v0.4.0 L2: возврат false тоже трактуем как сбой (защита от контракта хоста).
            Stopwatch watch = Stopwatch.StartNew();
            bool saved;
            try
            {
                saved = project.Save();
            }
            catch (Exception ex)
            {
                BridgeLog.Warn("bridge_project_save: Save failed: " + ex);
                return ProjectArgs.ProjectError("SAVE_FAILED", "project save failed: " + ex.Message);
            }
            watch.Stop();
            BridgeLog.Info("bridge_project_save: Save took " + watch.ElapsedMilliseconds + " ms");
            if (!saved)
            {
                return ProjectArgs.ProjectError("SAVE_FAILED", "project save returned false");
            }

            bool modified = true;
            try
            {
                modified = project.Modified;
            }
            catch
            {
            }

            return new Dictionary<string, object>
            {
                { "status", "ok" },
                { "saved", true },
                { "modified", modified }
            };
        }

        [cmd("bridge_project_create_model")]
        public object ProjectCreateModel(object[] args)
        {
            try
            {
                return ProjectCreateModelCore(args);
            }
            catch (Exception ex)
            {
                BridgeLog.Warn("bridge_project_create_model failed: " + ex);
                throw;
            }
        }

        private object ProjectCreateModelCore(object[] args)
        {
            ModelProject project = ProjectArgs.GetActiveModelProject();
            if (project == null)
            {
                return ProjectArgs.ProjectError(
                    "PROJECT_NOT_OPENED",
                    "no open model project — open or create a project first (bridge_project_open / bridge_project_create)");
            }

            string folderPathid = ProjectArgs.At(args, 0);
            string modelType = ProjectArgs.At(args, 1);
            string preferredName = ProjectArgs.At(args, 2);

            if (string.IsNullOrWhiteSpace(modelType))
            {
                // ТЗ v0.4.0 L4: входная ошибка — INVALID_ARGS, не ArgumentException
                return ProjectArgs.ProjectError("INVALID_ARGS", "modelType is required");
            }

            // Белый список (ТЗ_039 §1 + находка живой приёмки v0.4.0, отчёт 31 §3):
            // разрешены только dtm и application/dwg — оба проверены созданием с расширением
            // документа; остальные типы (rail/road/…) через именованный mkitem не подтверждены
            // (документные модели хоста создаются своими командами с диалогами).
            if (!AllowedFixedModelTypes.Contains(modelType))
            {
                return ProjectArgs.ProjectError(
                    "INVALID_ARGS",
                    "model type is not allowed: " + modelType +
                    " — allowed: dtm (.sfcx) and application/dwg (.dwp); other document models are created from the Robur UI");
            }

            IProjectModel folder;
            if (string.IsNullOrWhiteSpace(folderPathid))
            {
                // ТЗ v0.4.6 W11: project.Model == null — null ушёл бы в PluginCoreOps
                if (project.Model == null)
                {
                    return ProjectArgs.ProjectError(
                        "MODEL_CREATE_FAILED", "project has no root model to create the node in");
                }
                folder = project.Model;
            }
            else
            {
                int matches;
                folder = ProjectArgs.FindModelByPathidOrName(project, folderPathid, out matches);
                if (folder == null)
                {
                    // ТЗ v0.4.0 H1: matches > 1 → неоднозначность (теперь достижимо)
                    return matches > 1
                        ? ProjectArgs.ProjectError(
                            "ITEM_AMBIGUOUS",
                            "several project items match name: " + folderPathid + " (" + matches +
                            ") — use pathid from bridge_project_list_models")
                        : ProjectArgs.ProjectError("ITEM_NOT_FOUND", "folder not found: " + folderPathid);
                }

                if (!"folder".Equals(folder.ModelType, StringComparison.OrdinalIgnoreCase))
                {
                    return ProjectArgs.ProjectError(
                        "INVALID_ARGS",
                        "target is not a folder: " + folderPathid + " (modelType=" + folder.ModelType + ")");
                }
            }

            // Расширение документа (ТЗ v0.4.0, находка чертежа): кастомное имя mkitem берёт
            // дословно — документ (.dwp/.sfcx) есть только у имён с расширением, поэтому мост
            // дописывает его сам. Имя никогда не пустое → диалог хоста не открывается.
            string documentExtension;
            if (!ModelDocumentExtension.TryGetValue(modelType, out documentExtension))
            {
                documentExtension = string.Empty;
            }

            if (string.IsNullOrWhiteSpace(preferredName))
            {
                preferredName = DefaultModelName(modelType);
            }
            else
            {
                // ТЗ v0.4.4 M-3: валидация имени элемента ДО добавления расширения
                string nameErr = ProjectArgs.SanitizeItemName(preferredName, out string cleanName);
                if (nameErr != null)
                {
                    return ProjectArgs.ProjectError("INVALID_ARGS", nameErr);
                }
                preferredName = cleanName;
            }

            if (documentExtension.Length > 0 &&
                !preferredName.EndsWith(documentExtension, StringComparison.OrdinalIgnoreCase))
            {
                preferredName += documentExtension;
            }

            // Расширение удлиняет имя: суммарная длина тоже ограничена
            if (preferredName.Length > BridgeConfig.MaxProjectNameLength)
            {
                return ProjectArgs.ProjectError(
                    "INVALID_ARGS", "name is too long after extension: " + preferredName);
            }

            // ТЗ v0.4.0 M8: снимок детей до CreateModel — закрывает окно «хост создал узел
            // и бросил» (создан → created == null из-за исключения) без опоры на декомпиляцию.
            // Снимок по реестру GetModelIds() — GetChilds у контейнеров лениво пуст.
            List<IProjectModel> registryBefore = ProjectArgs.GetRegistryModels(project);
            string folderBaseDir = ProjectArgs.GetChildBaseDir(project, folder);
            List<string> childrenBefore = ProjectArgs.SnapshotChildUris(registryBefore, folderBaseDir);

            // ТЗ v0.4.1 M-11: гонка с UI-Undo — BeginUpdate при выполняющемся действии
            // бросает InvalidOperationException → точный код UI_BUSY вместо
            // PLUGIN_EXECUTION_FAILED от обёртки Robur.
            try
            {
                if (project.TransactionManager.ActionIsExecuting)
                {
                    return ProjectArgs.ProjectError(
                        "UI_BUSY", "transaction manager is executing an action — retry shortly");
                }
            }
            catch
            {
            }

            // ТЗ v0.4.0 M6: began-флаг — EndUpdate только после успешного BeginUpdate.
            bool began = false;
            IProjectModel created = null;
            // ТЗ v0.4.5-fix M-64: true ТОЛЬКО вокруг вызова PluginCoreOps (mkitem) —
            // Robur оборачивает исключения [cmd]-методов в Exception0, поэтому MessageException
            // в BridgeServer.ClassifyExecutionException недостижим; ловим его ЗДЕСЬ.
            bool inHostCreate = false;
            try
            {
                project.TransactionManager.BeginUpdate();
                began = true;

                Stopwatch watch = Stopwatch.StartNew();
                inHostCreate = true;
                created = PluginCoreOps.CreateModel(folder, modelType, preferredName);
                inHostCreate = false;
                watch.Stop();
                if (created == null)
                {
                    // CreateModel/mkitem → null: молчаливый отказ лицензии или
                    // незарегистрированный редактор (SurfaceIO SurfaceWriter.cs:46,
                    // ApiNotes/pitfalls.md §4).
                    return ProjectArgs.ProjectError(
                        "MODEL_CREATE_FAILED",
                        "model was not created (type: " + modelType +
                        ") — license check may have failed or the model editor is not registered");
                }

                BridgeLog.Info("bridge_project_create_model: mkitem took " + watch.ElapsedMilliseconds +
                    " ms; type=" + modelType);
                List<IProjectModel> registryAfter = ProjectArgs.GetRegistryModels(project);
                URI projectDir = project.Model != null && project.Model.Uri != null
                    ? project.Model.Uri.DirectoryUri
                    : null;
                Dictionary<string, object> model = ProjectArgs.DescribeModel(created, project, registryAfter, projectDir);
                model["status"] = "ok";
                model["requestedName"] = preferredName;
                // Аудит 2.3 + расширение документа: сравнение с фактическим именем файла узла
                // (оно содержит расширение) — против финального запрошенного имени.
                string actualName = null;
                try
                {
                    actualName = created.Uri != null ? created.Uri.LastPathComponent : null;
                }
                catch
                {
                }

                model["deduplicated"] = !string.IsNullOrEmpty(actualName) &&
                    !string.Equals(actualName, preferredName, StringComparison.Ordinal);
                return model;
            }
            catch (Exception ex)
            {
                // orphan-trap: созданный узел без данных роняет Robur при перерисовке/сохранении
                // (SurfaceIO ImportCommand.cs:409-434) — снимаем узел, ошибку отдаём наверх.
                if (created != null)
                {
                    try
                    {
                        folder.Remove(created, false);
                    }
                    catch (Exception exCleanup)
                    {
                        BridgeLog.Warn("bridge_project_create_model: orphan cleanup failed: " + exCleanup.Message);
                    }
                }
                else
                {
                    // ТЗ v0.4.0 M8: узел создан хостом, но CreateModel бросил → diff по реестру.
                    ProjectArgs.RemoveNewChildren(
                        folder, ProjectArgs.GetRegistryModels(project), folderBaseDir, childrenBefore);
                }

                // ТЗ v0.4.5-fix M-64: mkitem бросил MessageException (sFileExists, ФС,
                // UnlockWrite/UpdateModelsMasterStatus в finally) — Robur обернёт его в
                // Exception0 → BridgeServer получил бы PLUGIN_EXECUTION_FAILED. Возвращаем
                // MODEL_CREATE_FAILED здесь: ProjectError из [cmd] НЕ оборачивается
                // Exception0, orphan-cleanup выше уже выполнен, finally (EndUpdate) сработает.
                if (inHostCreate && ProjectArgs.TryFindMessageException(ex, out Exception msgEx))
                {
                    BridgeLog.Warn("bridge_project_create_model: mkitem failed: " + msgEx.Message);
                    return ProjectArgs.ProjectError(
                        "MODEL_CREATE_FAILED",
                        "model was not created (type: " + modelType + "): " + msgEx.Message);
                }

                throw;
            }
            finally
            {
                if (began)
                {
                    // ТЗ v0.4.1 M-2: EndUpdate может бросить (ActionIsExecuting) и замаскировать
                    // исходное исключение/оставить транзакцию открытой — глотаем с журналом.
                    try
                    {
                        project.TransactionManager.EndUpdate();
                    }
                    catch (Exception ex)
                    {
                        BridgeLog.Warn("EndUpdate failed: " + ex.Message);
                    }
                }
            }
        }

        [cmd("bridge_project_create_folder")]
        public object ProjectCreateFolder(object[] args)
        {
            try
            {
                return ProjectCreateFolderCore(args);
            }
            catch (Exception ex)
            {
                BridgeLog.Warn("bridge_project_create_folder failed: " + ex);
                throw;
            }
        }

        private object ProjectCreateFolderCore(object[] args)
        {
            ModelProject project = ProjectArgs.GetActiveModelProject();
            if (project == null)
            {
                return ProjectArgs.ProjectError(
                    "PROJECT_NOT_OPENED",
                    "no open model project — open or create a project first (bridge_project_open / bridge_project_create)");
            }

            string parentPathid = ProjectArgs.At(args, 0);
            string name = ProjectArgs.At(args, 1);
            if (string.IsNullOrWhiteSpace(name))
            {
                // ТЗ v0.4.0 L4: входная ошибка — INVALID_ARGS, не ArgumentException
                return ProjectArgs.ProjectError("INVALID_ARGS", "name is required");
            }

            // ТЗ v0.4.4 M-3: валидация имени элемента (папки) до проверок существования
            string nameErr = ProjectArgs.SanitizeItemName(name, out string cleanName);
            if (nameErr != null)
            {
                return ProjectArgs.ProjectError("INVALID_ARGS", nameErr);
            }
            name = cleanName;

            IProjectModel parent;
            if (string.IsNullOrWhiteSpace(parentPathid))
            {
                // ТЗ v0.4.6 W11: project.Model == null — null ушёл бы в PluginCoreOps
                if (project.Model == null)
                {
                    return ProjectArgs.ProjectError(
                        "MODEL_CREATE_FAILED", "project has no root model to create the folder in");
                }
                parent = project.Model;
            }
            else
            {
                int matches;
                parent = ProjectArgs.FindModelByPathidOrName(project, parentPathid, out matches);
                if (parent == null)
                {
                    // ТЗ v0.4.0 H1: matches > 1 → неоднозначность (теперь достижимо)
                    return matches > 1
                        ? ProjectArgs.ProjectError(
                            "ITEM_AMBIGUOUS",
                            "several project items match name: " + parentPathid + " (" + matches +
                            ") — use pathid from bridge_project_list_models")
                        : ProjectArgs.ProjectError("ITEM_NOT_FOUND", "parent folder not found: " + parentPathid);
                }

                if (!"folder".Equals(parent.ModelType, StringComparison.OrdinalIgnoreCase))
                {
                    return ProjectArgs.ProjectError(
                        "INVALID_ARGS",
                        "target is not a folder: " + parentPathid + " (modelType=" + parent.ModelType + ")");
                }
            }

            // Идемпотентность (аудит 2.1) + ТЗ v0.4.0 M1: факт существования определяем ДО
            // mkitem по имени ребёнка parent — ПО РЕЕСТРУ GetModelIds() (GetChilds у
            // контейнеров лениво пуст — отчёт 31). Имя, занятое не-папкой (моделью/
            // чертежом) — INVALID_ARGS, mkitem не вызывается.
            List<IProjectModel> registryBefore = ProjectArgs.GetRegistryModels(project);
            string parentBaseDir = ProjectArgs.GetChildBaseDir(project, parent);
            IProjectModel existingNode = ProjectArgs.FindChildByName(registryBefore, parentBaseDir, name, null);
            if (existingNode != null)
            {
                string holderType = null;
                try
                {
                    holderType = existingNode.ModelType;
                }
                catch
                {
                }

                if (!"folder".Equals(holderType, StringComparison.OrdinalIgnoreCase))
                {
                    return ProjectArgs.ProjectError(
                        "INVALID_ARGS",
                        "name is occupied by a non-folder item: " + name + " (modelType=" + holderType + ")");
                }
            }

            // ТЗ v0.4.6 W15 + v0.4.6-fix SMELL 8: идемпотентное попадание (existing-папка)
            // — UI_BUSY-проверка и транзакция BeginUpdate/EndUpdate не нужны: узел уже
            // существует, хост не вызывается
            if (existingNode != null)
            {
                URI existingDir = project.Model != null && project.Model.Uri != null
                    ? project.Model.Uri.DirectoryUri
                    : null;
                Dictionary<string, object> existingModel = ProjectArgs.DescribeModel(
                    existingNode, project, registryBefore, existingDir);
                existingModel["status"] = "ok";
                existingModel["existing"] = true;
                return existingModel;
            }
            List<string> childrenBefore = ProjectArgs.SnapshotChildUris(registryBefore, parentBaseDir);

            // ТЗ v0.4.1 M-11: как в create_model — UI_BUSY при выполняющемся действии.
            try
            {
                if (project.TransactionManager.ActionIsExecuting)
                {
                    return ProjectArgs.ProjectError(
                        "UI_BUSY", "transaction manager is executing an action — retry shortly");
                }
            }
            catch
            {
            }

            // ТЗ v0.4.0 M6: began-флаг — EndUpdate только после успешного BeginUpdate.
            bool began = false;
            // ТЗ v0.4.5-fix M-64: true ТОЛЬКО вокруг вызова PluginCoreOps (mkfolder) —
            // MessageException ловится в catch ниже, см. комментарий в create_model.
            bool inHostCreate = false;
            try
            {
                project.TransactionManager.BeginUpdate();
                began = true;

                inHostCreate = true;
                // ТЗ v0.4.6-fix SMELL 7: existing-ветка ушла в ранний return —
                // existingNode здесь всегда null
                IProjectModel folder = PluginCoreOps.CreateFolder(parent, name);
                inHostCreate = false;
                if (folder == null)
                {
                    return ProjectArgs.ProjectError(
                        "MODEL_CREATE_FAILED", "folder was not created (name: " + name + ")");
                }

                // ТЗ v0.4.1 M-3: пост-проверка типа — item exists but is not a folder
                // (страховка поверх pre-check FindChildByName).
                string createdFolderType = null;
                try
                {
                    createdFolderType = folder.ModelType;
                }
                catch
                {
                }

                if (!"folder".Equals(createdFolderType, StringComparison.OrdinalIgnoreCase))
                {
                    return ProjectArgs.ProjectError(
                        "INVALID_ARGS",
                        "item exists but is not a folder: " + name + " (modelType=" + createdFolderType + ")");
                }

                List<IProjectModel> registryAfter = ProjectArgs.GetRegistryModels(project);
                URI projectDir = project.Model != null && project.Model.Uri != null
                    ? project.Model.Uri.DirectoryUri
                    : null;
                Dictionary<string, object> model = ProjectArgs.DescribeModel(folder, project, registryAfter, projectDir);
                model["status"] = "ok";
                model["existing"] = false;  // ТЗ v0.4.6-fix SMELL 8: existing-ветка — ранний return
                return model;
            }
            catch (Exception ex)
            {
                // ТЗ v0.4.0 M7: orphan-cleanup по diff реестра — CreateFolder при исключении
                // мог оставить новый узел; хостовое поведение не перепроверяется (декомпиляции
                // на машине нет), защита bridge-side. (v0.4.6-fix SMELL 7: existing всегда
                // false — идемпотентное попадание уходит в ранний return)
                ProjectArgs.RemoveNewChildren(
                    parent, ProjectArgs.GetRegistryModels(project), parentBaseDir, childrenBefore);

                // ТЗ v0.4.5-fix M-64: mkfolder бросил MessageException — возвращаем
                // MODEL_CREATE_FAILED здесь (до throw; Robur иначе обернул бы в Exception0
                // → PLUGIN_EXECUTION_FAILED); orphan-cleanup выше уже выполнен.
                if (inHostCreate && ProjectArgs.TryFindMessageException(ex, out Exception msgEx))
                {
                    BridgeLog.Warn("bridge_project_create_folder: mkfolder failed: " + msgEx.Message);
                    return ProjectArgs.ProjectError(
                        "MODEL_CREATE_FAILED",
                        "folder was not created (name: " + name + "): " + msgEx.Message);
                }

                throw;
            }
            finally
            {
                if (began)
                {
                    // ТЗ v0.4.1 M-2: EndUpdate может бросить (ActionIsExecuting) и замаскировать
                    // исходное исключение/оставить транзакцию открытой — глотаем с журналом.
                    try
                    {
                        project.TransactionManager.EndUpdate();
                    }
                    catch (Exception ex)
                    {
                        BridgeLog.Warn("EndUpdate failed: " + ex.Message);
                    }
                }
            }
        }

        // ТЗ v0.4.0 M2: структурные типы создавать нельзя — "folder" (создание папок —
        // отдельная команда bridge_project_create_folder). Белый список AllowedFixedModelTypes
        // закрытый: всё вне него (включая "folder" и корневой тип) → INVALID_ARGS.

        private static string DefaultModelName(string modelType)
        {
            if ("dtm".Equals(modelType, StringComparison.OrdinalIgnoreCase))
            {
                return "Поверхность";
            }

            if ("application/dwg".Equals(modelType, StringComparison.OrdinalIgnoreCase))
            {
                return "Чертёж";
            }

            return "Модель";
        }
    }

    public class ModulePluginHost : PluginHostInitializator, IDisposable
    {
        static ModulePluginHost()
        {
            BridgeTrace.Write("Host .cctor");
        }

        public ModulePluginHost()
        {
            BridgeTrace.Write("ModulePluginHost .ctor");
        }

        protected override Type[] GetTypes() => new Type[] { typeof(Module) };

        public void Dispose()
        {
            // Отладка Dispose-пути (пункт 1): штатная выгрузка плагина должна попадать в bridge.log
            BridgeLog.Info("ModulePluginHost.Dispose -> BridgeServer.Stop");
            BridgeServer.Stop();
        }
    }
}
