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
        static PluginFactory()
        {
            // Altium resolves the factory's IClient signature (RT_ClientServerInterface,
            // which lives in Altium.Dxp.Interfaces) before the InvokePluginFactory body
            // runs, and in some versions that assembly is not loaded yet. The CLR runs this static
            // constructor when Altium instantiates the factory - i.e. before the method is
            // invoked - so the dependency resolver is in place in time.
            AI.Assistant.AssemblyResolver.Install();
        }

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
        /// Installs the dependency resolver (see <see cref="AI.Assistant.AssemblyResolver"/>).
        /// Kept as a public helper for the factory entry point; the resolver is also
        /// installed earlier via a module initializer so it is in place before Altium
        /// resolves any SDK signature.
        /// </summary>
        public static void InstallAssemblyResolver()
        {
            AssemblyResolver.Install();
        }

        public AIAssistantServerModule(RT_ClientServerInterface.IClient argClient, string argModuleName)
            : base(argModuleName)
        {
            _ = argClient; // Required by Altium's plugin factory contract.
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
