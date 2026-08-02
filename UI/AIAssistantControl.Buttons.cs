using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace AI.Assistant.Controls
{
    public partial class AIAssistantControl
    {
        // YouTube-style pill button (see YoutubeButtonTemplate in AIAssistantControl.xaml):
        // icon glyph comes from Button.Tag (Segoe MDL2 Assets), label from Button.Content.
        private Button MakeYoutubeButton(string glyph, string label, string tooltip)
        {
            return new Button
            {
                Tag = glyph,
                Content = label,
                Foreground = TextBrush,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                FontFamily = UiFont,
                FontSize = 13,
                Height = 36,
                Padding = new Thickness(0),
                Cursor = Cursors.Hand,
                ToolTip = tooltip,
                VerticalAlignment = VerticalAlignment.Center,
                Template = YoutubeButtonTemplate
            };
        }

        private void BuildActionBars()
        {
            if (_agentSource != null)
            {
                _heroAgentButton = MakeAgentMenuButton();
                _heroAgentSlot.Children.Add(_heroAgentButton);
                _agentButton = MakeAgentMenuButton();
                _chatAgentSlot.Children.Add(_agentButton);
            }
            else
            {
                _heroAgentSlot.Visibility = Visibility.Collapsed;
                _chatAgentSlot.Visibility = Visibility.Collapsed;
            }

            var copy = MakeYoutubeButton("\uE8C8", "Copy", "Copy last answer");
            copy.Margin = new Thickness(8, 0, 0, 0);
            copy.Click += (s, e) => CopyLastAnswer();
            _chatAgentSlot.Children.Add(copy);

            var newChat = MakeYoutubeButton("\uE710", "New chat", "Start a new session");
            newChat.Margin = new Thickness(8, 0, 0, 0);
            newChat.Click += (s, e) => NewSession();
            _heroAgentSlot.Children.Add(newChat);

            var chatNewChat = MakeYoutubeButton("\uE710", "New chat", "Start a new session");
            chatNewChat.Margin = new Thickness(8, 0, 0, 0);
            chatNewChat.Click += (s, e) => NewSession();
            _chatAgentSlot.Children.Add(chatNewChat);

            _chatResetButton = MakeYoutubeButton("\uE72C", "Reset", "Clear current session");
            _chatResetButton.Margin = new Thickness(8, 0, 0, 0);
            _chatResetButton.Click += (s, e) => ResetSession();
            _chatAgentSlot.Children.Add(_chatResetButton);
        }

        private void CopyLastAnswer()
        {
            var state = _activeState;
            if (state == null) return;
            string text = state.AssistantBubble != null ? state.AssistantBubble.Text : null;
            if (string.IsNullOrWhiteSpace(text)) return;
            try { Clipboard.SetText(text.TrimEnd('\n', '\r')); } catch { }
        }
    }
}
