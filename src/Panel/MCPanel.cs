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

        // Some SDK versions expose Dispose on the base class; some older versions do not.
#pragma warning disable 0108
        public void Dispose()
        {
            _form?.Dispose();
            _form = null;
        }
#pragma warning restore 0108
    }
}
