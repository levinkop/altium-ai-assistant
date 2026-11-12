using System;
using System.IO;
using System.Reflection;

namespace AI.Assistant
{
    /// <summary>
    /// Installs an AppDomain-level <see cref="AppDomain.AssemblyResolve"/> handler that
    /// locates the plugin's dependencies.
    ///
    /// Altium loads the extension from its own folder, the CLR probing path is bound to
    /// the Altium System directory, and the extension's .config (binding redirects) is
    /// ignored (X2.exe.config wins). The handler therefore probes the extension folder
    /// first (Newtonsoft.Json and any other shipped dependency) and, for Altium SDK
    /// assemblies, the Altium System directory as well.
    ///
    /// The SDK fallback exists because the plugin is built against the unsigned AD17 SDK,
    /// so its references to Altium.Dxp.* are weak (PublicKeyToken=null). A weak reference
    /// only binds to the strong-named Dxp assemblies when those are ALREADY loaded in the
    /// AppDomain (which happens early in AD18..AD23). In AD24+ the Dxp assemblies are not
    /// loaded yet when the extension is initialized, and the CLR refuses to satisfy an
    /// unsigned reference by probing, raising FileNotFoundException. The handler fixes
    /// that by loading the SDK assemblies from the Altium System directory.
    ///
    /// The handler must be registered before Altium resolves any Altium SDK signature
    /// (e.g. the RT_ClientServerInterface.IClient parameter of PluginFactory.
    /// InvokePluginFactory). A module initializer would be the ideal place, but the .NET
    /// Framework CLR ignores module initializers, so registration happens from the static
    /// constructor of CSharpPlugin.PluginFactory (runs before the factory method body)
    /// and again from AIAssistantServerModule.InstallAssemblyResolver for safety.
    /// </summary>
    public static class AssemblyResolver
    {
        private static readonly object Sync = new object();
        private static bool _installed;

        public static void Install()
        {
            lock (Sync)
            {
                if (_installed) return;
                _installed = true;
                AppDomain.CurrentDomain.AssemblyResolve += OnResolve;
            }
        }

        private static Assembly OnResolve(object sender, ResolveEventArgs e)
        {
            var requested = new AssemblyName(e.Name).Name;

            // Extension folder: any shipped dependency (Newtonsoft.Json, ...).
            string pluginDir;
            try { pluginDir = Path.GetDirectoryName(typeof(AssemblyResolver).Assembly.Location); }
            catch { pluginDir = AppDomain.CurrentDomain.BaseDirectory; }
            if (!string.IsNullOrEmpty(pluginDir))
            {
                var candidate = Path.Combine(pluginDir, requested + ".dll");
                if (File.Exists(candidate))
                    return Assembly.LoadFrom(candidate);
            }

            // Altium System directory: SDK assemblies (Altium.Dxp.*, Altium.SDK.Interfaces).
            if (IsSdkAssemblyName(requested))
            {
                var systemDir = FindSystemDirectory();
                if (!string.IsNullOrEmpty(systemDir))
                {
                    var candidate = Path.Combine(systemDir, requested + ".dll");
                    if (File.Exists(candidate))
                        return Assembly.LoadFrom(candidate);
                }
            }

            return null;
        }

        private static string FindSystemDirectory()
        {
            // If Altium already loaded one of its SDK assemblies, its Location IS the
            // System directory.
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                var name = asm.GetName().Name;
                if (!IsSdkAssemblyName(name)) continue;
                try
                {
                    var loc = asm.Location;
                    if (!string.IsNullOrEmpty(loc)) return Path.GetDirectoryName(loc);
                }
                catch { }
            }

            // Otherwise derive it from the process base directory (<install>\System).
            foreach (var candidate in new[] { AppDomain.CurrentDomain.BaseDirectory, Assembly.GetEntryAssembly()?.Location })
            {
                if (string.IsNullOrEmpty(candidate)) continue;
                var dir = candidate.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                    ? Path.GetDirectoryName(candidate)
                    : candidate;
                var sys = Path.Combine(dir, "System");
                if (Directory.Exists(sys)) return sys;
            }

            return null;
        }

        private static bool IsSdkAssemblyName(string name)
        {
            return name.StartsWith("Altium.Dxp", StringComparison.Ordinal)
                || name.StartsWith("Altium.SDK", StringComparison.Ordinal)
                || name.StartsWith("Altium.Edp", StringComparison.Ordinal)
                || name == "Altium.SDK";
        }
    }
}