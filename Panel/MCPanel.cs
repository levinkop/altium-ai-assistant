using System;
using DXP;

namespace AI.Assistant
{
    public class MCPanel : ServerPanelView, IDisposable
    {
        public const string PanelName = "AI";

        private MCPanelForm _form;

        public MCPanel(MCPanelForm form, string name)
            : base(form, name, "AI")
        {
            _form = form;
        }

        public MCPanelForm PanelForm
        {
            get { return _form; }
        }

        public void Dispose()
        {
            _form?.Dispose();
            _form = null;
        }
    }
}
