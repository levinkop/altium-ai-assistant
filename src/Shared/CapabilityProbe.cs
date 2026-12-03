using System;
using System.Collections.Generic;
using System.Reflection;

namespace AI.Assistant
{
    /// <summary>
    /// Detects the Altium environment at runtime: product version, available SDK
    /// assemblies and feature flags. Tool modules consult this to register only the
    /// tools that work in the current installation (e.g. some older installations lack Rt_Schematic).
    /// </summary>
    public static class CapabilityProbe
    {
        private static bool _probed;
        private static readonly object Sync = new object();
        private static readonly Dictionary<string, object> _caps = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Runs detection once and caches the result.</summary>
        public static void Probe()
        {
            if (_probed) return;
            lock (Sync)
            {
                if (_probed) return;

                var caps = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
                {
                    ["PcbServer"] = AltiumHelper.IsPcbServerRunning,
                    ["SchServer"] = AltiumHelper.IsSchServerRunning,
                    ["EdpInterfaces"] = AssemblyLoaded("Altium.Edp.Interfaces"),
                    ["RtSchematic"] = TypeExists("Rt_Schematic.RT_Workspace") || TypeExists("Rt_Schematic.RT_WorkSpace"),
                    ["AltiumSDK"] = TypeExists("PCB.GlobalVars") && TypeExists("SCH.GlobalVars"),
                    ["Version"] = DetectVersion()
                };

                // Publish only after every value has been computed so no caller can
                // observe a partial snapshot.
                _caps.Clear();
                foreach (var kv in caps) _caps[kv.Key] = kv.Value;
                _probed = true;
            }
        }

        /// <summary>Returns the detected capability set (probes on first call).</summary>
        public static Dictionary<string, object> Snapshot()
        {
            Probe();
            return new Dictionary<string, object>(_caps, StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>Checks a single capability flag; unknown names yield false.</summary>
        public static bool Has(string name)
        {
            Probe();
            object v;
            return _caps.TryGetValue(name, out v) && v is bool && (bool)v;
        }

        /// <summary>Detected Altium major version string (e.g. "21", "17") or "unknown".</summary>
        public static string AltiumVersion
        {
            get { Probe(); return _caps.ContainsKey("Version") ? _caps["Version"].ToString() : "unknown"; }
        }

        private static bool AssemblyLoaded(string name)
        {
            try
            {
                foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
                    if (string.Equals(asm.GetName().Name, name, StringComparison.OrdinalIgnoreCase))
                        return true;
            }
            catch (Exception ex) { Catch.Log(ex); }
            return false;
        }

        private static bool TypeExists(string fullName)
        {
            try
            {
                if (Type.GetType(fullName, false) != null) return true;
                foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    try { if (asm.GetType(fullName, false) != null) return true; } catch (Exception ex) { Catch.Log(ex); }
                }
            }
            catch (Exception ex) { Catch.Log(ex); }
            return false;
        }

        private static string DetectVersion()
        {
            try
            {
                object client = DXP.GlobalVars.Client;
                if (client != null)
                {
                    string f = client.GetType().GetProperty("ProductVersion") != null
                        ? Convert.ToString(client.GetType().GetProperty("ProductVersion").GetValue(client, null))
                        : null;
                    if (!string.IsNullOrEmpty(f)) return f;
                }
            }
            catch (Exception ex) { Catch.Log(ex); }
            try
            {
                string exe = System.Diagnostics.Process.GetCurrentProcess().MainModule.FileVersionInfo.FileVersion;
                if (!string.IsNullOrEmpty(exe)) return exe;
            }
            catch (Exception ex) { Catch.Log(ex); }
            return "unknown";
        }
    }
}
