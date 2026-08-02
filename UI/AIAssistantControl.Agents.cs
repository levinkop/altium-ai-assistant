using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace AI.Assistant.Controls
{
    public partial class AIAssistantControl
    {
        private Button MakeAgentMenuButton()
        {
            var btn = MakeYoutubeButton("\uE77B", "Agent", "Switch agent / settings");
            btn.Click += (s, e) => OpenAgentMenu(btn);
            return btn;
        }

        private void UpdateAgentButton()
        {
            string name = _agentSource != null && !string.IsNullOrEmpty(_agentSource.ActiveAgentName)
                ? _agentSource.ActiveAgentName
                : "Agent";
            if (name.Length > 32)
                name = name.Substring(0, 29) + "...";
            if (_agentButton != null) _agentButton.Content = name;
            if (_heroAgentButton != null) _heroAgentButton.Content = name;
        }

        private void OpenAgentMenu(Button owner)
        {
            if (_agentSource == null) return;

            var menu = new ContextMenu
            {
                PlacementTarget = owner,
                Placement = PlacementMode.Bottom
            };
            foreach (var a in _agentSource.Agents)
            {
                var item = new MenuItem
                {
                    Header = a.Name,
                    Tag = a.Id,
                    IsCheckable = true,
                    IsChecked = (a.Id == _agentSource.ActiveAgentId)
                };
                item.Click += (s, e) => SelectAgent((string)((MenuItem)s).Tag);
                menu.Items.Add(item);
            }

            if (_openAgentSettings != null)
            {
                menu.Items.Add(new Separator());
                var settingsItem = new MenuItem { Header = "Settings... (API keys / local model)" };
                settingsItem.Click += (s, e) =>
                {
                    menu.IsOpen = false;
                    try { _openAgentSettings(); }
                    finally { UpdateAgentButton(); }
                };
                menu.Items.Add(settingsItem);
            }

            owner.ContextMenu = menu;
            menu.IsOpen = true;
        }

        private void SelectAgent(string id)
        {
            if (_agentSource == null) return;
            _agentSource.SelectAgent(id);
            UpdateAgentButton();
        }

        private static ContextMenu MakeCopyMenu()
        {
            var copy = new MenuItem { Header = "Copy" };
            copy.Click += (s, e) =>
            {
                try
                {
                    if (s is MenuItem mi && mi.Parent is ContextMenu cm && cm.PlacementTarget is TextBox tb)
                    {
                        string text = tb.SelectedText.Length > 0 ? tb.SelectedText : tb.Text;
                        if (text.Length > 0)
                            Clipboard.SetText(text);
                    }
                }
                catch { }
            };
            var menu = new ContextMenu();
            menu.Items.Add(copy);
            return menu;
        }
    }
}
