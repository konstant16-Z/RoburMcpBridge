// RoburMcpBridge — Module.cs (v0.3.8)
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using Topomatic.ApplicationPlatform;
using Topomatic.ApplicationPlatform.Plugins;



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
            BridgeLog.Info("module initialized; pid=" + Process.GetCurrentProcess().Id);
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
                throw new InvalidOperationException("application host is not available");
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
                throw new ArgumentException("path is required");
            }

            path = Path.GetFullPath(path);
            if (!File.Exists(path))
            {
                // Бонус: точный код вместо throw — Robur обернул бы исключение в обфусцированную
                // обёртку, и мост вернул бы INTERNAL_ERROR (см. отчёт 21)
                return ProjectArgs.ProjectError("PROJECT_NOT_FOUND", "project file not found: " + path);
            }

            IApplicationHost host = ApplicationHost.Current;
            if (host == null || host.Plugins == null)
            {
                throw new InvalidOperationException("application host is not available");
            }

            ProjectTypeInfo info = host.GetProjectInfo(DefaultProjectAlias);
            if (info != null && !info.IsMatchExtension(Path.GetExtension(path)))
            {
                throw new ArgumentException("unsupported project extension: " + Path.GetExtension(path));
            }

            Project project = host.Plugins.Execute("openfile", new object[] { ProjectArgs.ToLocalUri(path) }) as Project;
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
                throw new ArgumentException("name is required");
            }

            IApplicationHost host = ApplicationHost.Current;
            if (host == null)
            {
                throw new InvalidOperationException("application host is not available");
            }

            ProjectTypeInfo info = host.GetProjectInfo(alias);
            if (info == null)
            {
                throw new ArgumentException("unknown project type: " + alias);
            }

            if (string.IsNullOrWhiteSpace(folder))
            {
                folder = host.DefaultProjectDirectory;
            }

            // Шаблон обязателен: путь CreateProject(null, ...) (пустой проект)
            // падает NRE внутри ModelProject.OnInitializeEmpty (iprojectModel_0.Uri == null).
            string templatePath = ProjectArgs.ResolveTemplate(template, host.InstalledTemplatePath);
            if (!File.Exists(templatePath))
            {
                // Бонус: точный код вместо throw (Robur обернул бы в обфусцированную обёртку)
                return ProjectArgs.ProjectError("PROJECT_NOT_FOUND", "project template not found: " + templatePath);
            }

            string fullFolder = Path.GetFullPath(ProjectArgs.ToFilePath(folder));

            // v0.3.5 (п.6): папка вне доверенных хранилищ → reject сразу, без ожидания и
            // без побочных эффектов. CreateProject из недоверенного места (например %TEMP%)
            // не возвращает управление 156–515 с (окно ленты Form2 — PROTOCOL.md, отчёт 20).
            // Доверенные корни — через API Robur (FileManager.HasDrive: префикс-сверка
            // local:/// URI с зарегистрированными хранилищами); ключ реестра Drives
            // не хардкодим. Преобразование в local:/// — тем же кодом, что ProjectArgs.ToLocalUri.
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

            if (!Directory.Exists(fullFolder))
            {
                Directory.CreateDirectory(fullFolder);
            }

            Stopwatch watch = Stopwatch.StartNew();
            Project project = host.CreateProject(templatePath, name, locationUri, alias, false);
            watch.Stop();
            BridgeLog.Info("bridge_project_create: CreateProject took " + watch.ElapsedMilliseconds + " ms");
            return ProjectArgs.Describe(project);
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
