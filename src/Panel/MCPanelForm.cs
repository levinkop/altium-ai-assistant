using System;
using System.Windows.Forms;
using System.Windows.Forms.Integration;
using AI.Assistant.Controls;
using DXP;

namespace AI.Assistant
{
    public class MCPanelForm : ServerPanelForm
    {
        private AIAssistantControl _wpfControl;
        private ElementHost _elementHost;

        public MCPanelForm()
        {
            MainThreadDispatcher.CaptureMainThread();
            InitializeComponent();
        }

        private void InitializeComponent()
        {
            _wpfControl = new AIAssistantControl(CommandExecutor.ExecuteAsync, App.Agents, App.Agents, ApiKeysForm.Open, AgentSettingsForm.Open, CommandExecutor.ExecuteWithAttachmentsAsync);
            _elementHost = new ElementHost
            {
                Dock = DockStyle.Fill,
                Child = _wpfControl
            };

            AutoScaleDimensions = new System.Drawing.SizeF(96F, 96F);
            AutoScaleMode = System.Windows.Forms.AutoScaleMode.Dpi;
            ClientSize = new System.Drawing.Size(600, 400);
            Controls.Add(_elementHost);
            FormBorderStyle = System.Windows.Forms.FormBorderStyle.None;
            Name = "AIAssistantPanelForm";
            Text = "AI Assistant";
        }

        public void Log(string message)
        {
            _wpfControl?.Log(message);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _wpfControl?.DisposeViewModel();
                _elementHost?.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
