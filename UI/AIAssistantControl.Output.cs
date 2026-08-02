using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace AI.Assistant.Controls
{
    public partial class AIAssistantControl
    {
        private void AppendAnswer(SessionState state, string text)
        {
            state.PendingAnswer += text + "\n";
        }

        private void OnStreamTick()
        {
            foreach (var s in _sessions)
            {
                if (string.IsNullOrEmpty(s.PendingAnswer)) continue;
                string chunk = TakeChunk(s.PendingAnswer, 2, out string rest);
                s.PendingAnswer = rest;
                if (chunk.Length == 0) continue;
                TextBox bubble = s.PendingBubble;
                if (bubble == null)
                {
                    bubble = MakeSelectableTextBox("", Brushes.Transparent, TextBrush);
                    s.OutputPanel.Children.Add(bubble);
                    s.PendingBubble = bubble;
                    s.AssistantBubble = bubble;
                }
                bubble.Text += chunk;
                ScrollToBottom(s);
            }
        }

        private static string TakeChunk(string pending, int maxWords, out string rest)
        {
            int count = 0, pos = 0;
            while (pos < pending.Length && count < maxWords)
            {
                int start = pos;
                while (pos < pending.Length && !char.IsWhiteSpace(pending[pos])) pos++;
                if (pos > start)
                    count++;
                else
                    pos++;
            }
            rest = pending.Substring(pos);
            return pending.Substring(0, pos);
        }

        private void HandleError(SessionState state, string text)
        {
            if (state.LastStepGlyph != null)
            {
                state.LastStepGlyph.Text = "\u2717";
                state.LastStepGlyph.Foreground = ErrorBrush;
                state.LastStepGlyph = null;
            }
            FinishReasoning(state);
            AddOutputLine(state, text, ErrorBrush);
            ScrollToBottom(state);
        }

        private void AddUserMessage(SessionState state, string text)
        {
            var tb = MakeSelectableTextBox(text, Brushes.Transparent, UserTextBrush);
            tb.TextAlignment = TextAlignment.Right;
            var border = new Border
            {
                Background = UserBubbleBrush,
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(10, 6, 10, 6),
                Child = tb,
                MaxWidth = 560,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(48, 6, 0, 6)
            };
            state.OutputPanel.Children.Add(border);
            ScrollToBottom(state);
        }

        private TextBox MakeSelectableTextBox(string text, Brush background, Brush foreground)
        {
            return new TextBox
            {
                Text = text,
                Foreground = foreground,
                Background = background,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0),
                FontFamily = MonoFont,
                FontSize = 14,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 2, 0, 2),
                IsReadOnly = true,
                IsReadOnlyCaretVisible = false,
                SelectionBrush = SelectionBrushColor,
                ContextMenu = MakeCopyMenu()
            };
        }

        private void AddOutputLine(SessionState state, string text, Brush brush)
        {
            var tb = MakeSelectableTextBox(text, Brushes.Transparent, brush);
            state.OutputPanel.Children.Add(tb);
        }

        public void Log(string message)
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.Invoke(() => Log(message));
                return;
            }
            if (_activeState == null)
                NewSession();
            AddOutputLine(_activeState, $"[{DateTime.Now:HH:mm:ss}] {message}", DimBrush);
            ScrollToBottom(_activeState);
        }

        private void ScrollToBottom(SessionState state)
        {
            state?.Scroller?.ScrollToBottom();
        }
    }
}
