using System;
using System.IO;
using System.Reflection;
using Topomatic.ApplicationPlatform.Plugins;

namespace McpProbe
{
    internal partial class ProbeModule : PluginInitializator
    {
        private static readonly string LogPath =
            Path.Combine(Path.GetTempPath(), "mcpprobe-load.log");

        static ProbeModule()
        {
            Write("static ctor");
        }

        public ProbeModule()
        {
            Write("ctor");
        }

        public override void Initialize(PluginFactory factory)
        {
            Write("Initialize begin");
            base.Initialize(factory);
            var ser = new System.Web.Script.Serialization.JavaScriptSerializer();
            Write("Initialize done, webjson=" + ser.Serialize(1));
        }

        [cmd("mcpprobe_ping")]
        public string Ping()
        {
            Write("cmd mcpprobe_ping");
            return "pong";
        }

        private static void Write(string stage)
        {
            try
            {
                File.AppendAllText(LogPath,
                    DateTime.Now.ToString("o") + " [" + System.Diagnostics.Process.GetCurrentProcess().Id +
                    "] " + stage + Environment.NewLine);
            }
            catch { }
        }
    }

    public class ProbePluginHost : PluginHostInitializator
    {
        static ProbePluginHost()
        {
            ProbeModuleTrace("host static ctor");
        }

        public ProbePluginHost()
        {
            ProbeModuleTrace("host ctor");
        }

        protected override Type[] GetTypes() => new Type[] { typeof(ProbeModule) };

        private static void ProbeModuleTrace(string stage)
        {
            try
            {
                File.AppendAllText(Path.Combine(Path.GetTempPath(), "mcpprobe-load.log"),
                    DateTime.Now.ToString("o") + " [" + System.Diagnostics.Process.GetCurrentProcess().Id +
                    "] " + stage + Environment.NewLine);
            }
            catch { }
        }
    }
}
