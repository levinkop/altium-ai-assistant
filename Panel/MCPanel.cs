using System;
using DXP;

namespace AI.Assistant
{
    public class MCPanel : ServerPanelView, IDisposable
    {
        public const string PanelName = "MCPanel";

        private MCPanelForm _form;

        public MCPanel(MCPanelForm form, string name)
            : base(form, name, "AI Assistant")
        {
            _form = form;
        }

        public MCPanelForm PanelForm
        {
            get { return _form; }
        }

        public new void Dispose()
        {
            _form?.Dispose();
        }
    }
}
