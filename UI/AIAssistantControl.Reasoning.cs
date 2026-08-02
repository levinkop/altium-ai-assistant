using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace AI.Assistant.Controls
{
    public partial class AIAssistantControl
    {
        private void OnSpinnerTick()
        {
            _spinnerIndex = (_spinnerIndex + 1) % SpinnerFrames.Length;
            string frame = SpinnerFrames[_spinnerIndex];
            foreach (var s in _sessions)
            {
                if (s.ReasoningRunning && s.ReasoningHeader != null)
                    s.ReasoningHeader.Content = frame + " Reasoning\u2026";
            }
        }

        private void EnsureReasoning(SessionState state)
        {
            if (state.ReasoningHeader != null) return;

            state.ReasoningPanel = new StackPanel
            {
                Margin = new Thickness(0, 0, 0, 2),
                Visibility = Visibility.Collapsed
            };
            state.ReasoningHeader = new Button
            {
                Content = SpinnerFrames[0] + " Reasoning\u2026",
                Foreground = DimBrush,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                FontFamily = UiFont,
                FontSize = 12,
                Padding = new Thickness(0, 2, 0, 2),
                Cursor = Cursors.Hand,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Left,
                Template = LinkButtonTemplate
            };
            state.ReasoningHeader.Click += (s, e) => ToggleReasoning(state);
            state.ReasoningRunning = true;
            state.ReasoningCount = 0;
            state.ReasoningExpanded = false;

            state.OutputPanel.Children.Add(state.ReasoningHeader);
            state.OutputPanel.Children.Add(state.ReasoningPanel);
            ScrollToBottom(state);
        }

        private void ToggleReasoning(SessionState state)
        {
            state.ReasoningExpanded = !state.ReasoningExpanded;
            if (state.ReasoningPanel != null)
                state.ReasoningPanel.Visibility = state.ReasoningExpanded ? Visibility.Visible : Visibility.Collapsed;
            if (state.ReasoningHeader != null)
            {
                string chevron = state.ReasoningExpanded ? "\u25BC " : "\u25B6 ";
                state.ReasoningHeader.Content = chevron + "Reasoning" + (state.ReasoningCount > 0 ? " (" + state.ReasoningCount + ")" : "");
            }
        }

        private void FinishReasoning(SessionState state)
        {
            if (state.ReasoningHeader == null) return;
            state.ReasoningRunning = false;

            if (state.ReasoningCount == 0)
            {
                state.OutputPanel.Children.Remove(state.ReasoningHeader);
                state.OutputPanel.Children.Remove(state.ReasoningPanel);
                state.ReasoningHeader = null;
                state.ReasoningPanel = null;
                return;
            }
            state.ReasoningHeader.Content = "\u25B6 Reasoning (" + state.ReasoningCount + ")";
        }

        private void BeginStep(SessionState state, string text)
        {
            EnsureReasoning(state);
            state.ReasoningCount++;

            var glyph = new TextBlock
            {
                Text = "\u2022",
                Foreground = DimBrush,
                FontFamily = MonoFont,
                FontSize = 13,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(2, 2, 6, 0)
            };
            var textBox = MakeSelectableTextBox(text, Brushes.Transparent, DimBrush);
            textBox.Margin = new Thickness(0);

            var row = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 2, 0, 0) };
            DockPanel.SetDock(glyph, Dock.Left);
            row.Children.Add(glyph);
            row.Children.Add(textBox);

            state.ReasoningPanel.Children.Add(row);
            state.LastStepGlyph = glyph;
            ScrollToBottom(state);
        }

        private void FinishStep(SessionState state, string resultText)
        {
            if (state.LastStepGlyph != null)
            {
                bool ok = !resultText.StartsWith("Error", StringComparison.OrdinalIgnoreCase);
                state.LastStepGlyph.Text = ok ? "\u2713" : "\u2717";
                state.LastStepGlyph.Foreground = ok ? OkBrush : ErrorBrush;
                state.LastStepGlyph = null;
            }
            if (!string.IsNullOrWhiteSpace(resultText))
            {
                var tb = MakeSelectableTextBox(resultText, Brushes.Transparent, DimBrush);
                tb.Margin = new Thickness(24, 1, 0, 2);
                state.ReasoningPanel.Children.Add(tb);
            }
            ScrollToBottom(state);
        }

        /// <summary>Renders a plan block (agent's step-by-step plan) as a collapsible card.</summary>
        private void ShowPlan(SessionState state, string text)
        {
            if (state.PlanHeader == null)
            {
                state.PlanHeader = new Button
                {
                    Content = "\u25B6 Plan",
                    Foreground = PlanBrush,
                    Background = Brushes.Transparent,
                    BorderThickness = new Thickness(0),
                    FontFamily = UiFont,
                    FontSize = 12,
                    FontWeight = FontWeights.Bold,
                    Padding = new Thickness(0, 4, 0, 2),
                    Cursor = Cursors.Hand,
                    HorizontalAlignment = System.Windows.HorizontalAlignment.Left,
                    Template = LinkButtonTemplate
                };
                state.PlanHeader.Click += (s, e) => TogglePlan(state);

                state.PlanBox = MakeSelectableTextBox("", Brushes.Transparent, PlanBrush);
                state.PlanBox.Margin = new Thickness(0, 0, 0, 6);

                state.OutputPanel.Children.Add(state.PlanHeader);
                state.OutputPanel.Children.Add(state.PlanBox);
            }
            else
            {
                state.OutputPanel.Children.Remove(state.PlanHeader);
                state.OutputPanel.Children.Remove(state.PlanBox);
                state.OutputPanel.Children.Add(state.PlanHeader);
                state.OutputPanel.Children.Add(state.PlanBox);
            }

            state.PlanBox.Text = text;
            state.PlanBox.Visibility = Visibility.Visible;
            state.PlanHeader.Content = "\u25BC Plan";
            ScrollToBottom(state);
        }

        private void TogglePlan(SessionState state)
        {
            if (state.PlanBox == null || state.PlanHeader == null) return;
            bool expanded = state.PlanBox.Visibility != Visibility.Visible;
            state.PlanBox.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
            state.PlanHeader.Content = expanded ? "\u25BC Plan" : "\u25B6 Plan";
        }
    }
}
