using System;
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
            return new AI.Assistant.AIAssistantServerModule(client, "AI.Assistant");
        }
    }
}

namespace AI.Assistant
{
    [ClassInterface(ClassInterfaceType.AutoDispatch)]
    public class AIAssistantServerModule : ServerModule
    {
        public AIAssistantServerModule(RT_ClientServerInterface.IClient argClient, string argModuleName)
            : base(argModuleName)
        {
            try
            {
                MCPServer.Instance.Initialize();

                MCPanelForm panelForm = new MCPanelForm();
                MCPanel panel = new MCPanel(panelForm, MCPanel.PanelName);
                Commands.Panel = panel;

                if (panel != null)
                {
                    AddServerView(panel);
                    GlobalVars.Client.AddServerView(panel);
                }

                if (MCPSettings.AutoStart)
                    MCPServer.Instance.Start();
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
