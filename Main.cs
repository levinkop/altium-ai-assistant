using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using DXP;

namespace CSharpPlugin
{
    public interface IPluginFactory
    {
        object InvokePluginFactory(RT_ClientServerInterface.IClient client);
    }

    [ClassInterface(ClassInterfaceType.None)]
    public class PluginFactory : IPluginFactory
    {
        public object InvokePluginFactory(RT_ClientServerInterface.IClient client)
        {
            AI.Assistant.AIAssistantServerModule.InstallAssemblyResolver();
            return new AI.Assistant.AIAssistantServerModule(client, "AI.Assistant");
        }
    }
}

namespace AI.Assistant
{
    [ClassInterface(ClassInterfaceType.AutoDispatch)]
    public class AIAssistantServerModule : ServerModule
    {
        /// <summary>
        /// Altium loads the extension from its own folder but the CLR probing path is bound
        /// to the Altium System directory, and the extension's .config (binding redirects)
        /// is ignored (DXP.exe.config wins). Hook AssemblyResolve so Newtonsoft.Json.dll
        /// (and any other dependency sitting next to this assembly) is loaded from here.
        /// </summary>
        public static void InstallAssemblyResolver()
        {
            AppDomain.CurrentDomain.AssemblyResolve += (s, e) =>
            {
                var requested = new AssemblyName(e.Name).Name;

                string dir;
                try { dir = Path.GetDirectoryName(typeof(AIAssistantServerModule).Assembly.Location); }
                catch { dir = AppDomain.CurrentDomain.BaseDirectory; }

                var candidate = Path.Combine(dir, requested + ".dll");
                return File.Exists(candidate) ? Assembly.LoadFrom(candidate) : null;
            };
        }

        public AIAssistantServerModule(RT_ClientServerInterface.IClient argClient, string argModuleName)
            : base(argModuleName)
        {
            try
            {
                App.Initialize();

                MCPanelForm panelForm = new MCPanelForm();
                MCPanel panel = new MCPanel(panelForm, MCPanel.PanelName);
                Commands.Panel = panel;

                if (panel != null)
                {
                    AddServerView(panel);
                    GlobalVars.Client.AddServerView(panel);
                }

                if (MCPSettings.AutoStart)
                    App.Server.Start();
            }
            catch (Exception ex)
            {
                System.Windows.Forms.MessageBox.Show(
                    $"AI Assistant failed to initialize:\n{ex.Message}",
                    "AI Assistant Error",
                    System.Windows.Forms.MessageBoxButtons.OK,
                    System.Windows.Forms.MessageBoxIcon.Error);
            }
        }

        protected override RT_ClientServerInterface.IServerDocument NewDocumentInstance(string kind, string fileName)
        {
            return null;
        }
    }
}
