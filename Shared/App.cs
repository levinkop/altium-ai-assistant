using System;

namespace AI.Assistant
{
    /// <summary>
    /// Composition root for the plugin's long-lived services. Owns the MCP server and
    /// the agent manager and their lifecycle, replacing the old global singletons
    /// (MCPServer.Instance / AgentManager.Instance). Services are created exactly once
    /// from here; tests can pass their own instances via <see cref="Initialize"/>.
    /// </summary>
    public static class App
    {
        private static readonly object Sync = new object();

        public static MCPServer Server { get; private set; }
        public static AgentManager Agents { get; private set; }

        /// <summary>Creates the services exactly once. Optional custom instances for tests.</summary>
        public static void Initialize(MCPServer server = null, AgentManager agentManager = null)
        {
            lock (Sync)
            {
                if (Server != null) return;
                Server = server ?? new MCPServer();
                Server.Initialize();
                Agents = agentManager ?? new AgentManager();
            }
        }

        /// <summary>Stops the MCP server and drops the service references (Altium exit / tests).</summary>
        public static void Shutdown()
        {
            lock (Sync)
            {
                try { Server?.Stop(); }
                catch (Exception ex) { Catch.Log("App.Shutdown", ex); }
                Server = null;
                Agents = null;
            }
        }
    }
}
