using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace AI.Assistant.Controls
{
    public partial class AIAssistantControl
    {
        private SessionState CreateSessionState()
        {
            AgentSessionInfo info = _sessionSource != null
                ? _sessionSource.CreateSession()
                : new AgentSessionInfo { Id = Guid.NewGuid().ToString("N"), Name = "Session " + (_sessions.Count + 1) };

            var state = new SessionState { Id = info.Id, Name = info.Name };
            state.OutputPanel = new StackPanel { Margin = new Thickness(16, 12, 16, 8) };
            state.Scroller = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = state.OutputPanel,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0)
            };
            _sessions.Add(state);
            _chatHost.Children.Add(state.Scroller);
            return state;
        }

        private void SyncSessions()
        {
            if (_sessionSource == null) return;

            var keep = new HashSet<string>(_sessionSource.Sessions.Select(s => s.Id));
            for (int i = _sessions.Count - 1; i >= 0; i--)
                if (!keep.Contains(_sessions[i].Id))
                    RemoveSessionState(_sessions[i]);

            var current = new HashSet<string>(_sessions.Select(s => s.Id));
            foreach (var s in _sessionSource.Sessions)
                if (!current.Contains(s.Id))
                    _sessions.Add(MakeStateFor(s));
        }

        private SessionState MakeStateFor(AgentSessionInfo info)
        {
            var state = new SessionState { Id = info.Id, Name = info.Name };
            state.OutputPanel = new StackPanel { Margin = new Thickness(16, 12, 16, 8) };
            state.Scroller = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = state.OutputPanel,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0)
            };
            _chatHost.Children.Add(state.Scroller);
            return state;
        }

        private void RemoveSessionState(SessionState s)
        {
            _chatHost.Children.Remove(s.Scroller);
            _sessions.Remove(s);
        }

        private void RebuildTabs()
        {
            _tabBar.Children.Clear();
            foreach (var s in _sessions)
                _tabBar.Children.Add(MakeTab(s));
            UpdateTabVisuals();
        }

        private Border MakeTab(SessionState s)
        {
            var closeBtn = new Button
            {
                Content = "\u00D7",
                Foreground = DimBrush,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                FontFamily = UiFont,
                FontSize = 12,
                Padding = new Thickness(2, 0, 4, 0),
                Cursor = Cursors.Hand,
                VerticalAlignment = VerticalAlignment.Center,
                Template = PlainButtonTemplate
            };
            closeBtn.Click += (s2, e2) => CloseSession(s.Id);

            var nameBtn = new Button
            {
                Content = s.Name,
                Foreground = TextBrush,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                FontFamily = UiFont,
                FontSize = 12,
                Padding = new Thickness(8, 0, 2, 0),
                Cursor = Cursors.Hand,
                VerticalAlignment = VerticalAlignment.Center,
                Template = PlainButtonTemplate
            };
            nameBtn.Click += (s2, e2) => ActivateSession(s.Id);

            var dock = new DockPanel { LastChildFill = false, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(closeBtn, Dock.Right);
            dock.Children.Add(closeBtn);
            dock.Children.Add(nameBtn);

            var border = new Border
            {
                Child = dock,
                Margin = new Thickness(0, 0, 6, 0),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(6, 0, 2, 0),
                Background = InputBgBrush,
                VerticalAlignment = VerticalAlignment.Center,
                Height = 24
            };
            s.TabBorder = border;
            s.NameButton = nameBtn;
            return border;
        }

        private void UpdateTabVisuals()
        {
            foreach (var s in _sessions)
            {
                if (s.TabBorder == null) continue;
                s.TabBorder.Background = (s == _activeState) ? ActiveTabBrush : InputBgBrush;
            }
        }

        private void SetSessionName(SessionState state, string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return;
            string trimmed = name.Trim();
            state.Name = trimmed;
            if (state.NameButton == null) return;
            string label = trimmed.Length > 28 ? trimmed.Substring(0, 27) + "\u2026" : trimmed;
            state.NameButton.Content = label;
            state.NameButton.ToolTip = trimmed;
        }

        private void ActivateSession(string id)
        {
            var state = _sessions.FirstOrDefault(s => s.Id == id);
            if (state == null) return;
            _activeState = state;
            _sessionSource?.ActivateSession(id);
            foreach (var s in _sessions)
                s.Scroller.Visibility = (s == state) ? Visibility.Visible : Visibility.Collapsed;
            UpdateTabVisuals();
            UpdateViewMode();
            _inputBox.Focus();
        }

        private void NewSession()
        {
            var state = CreateSessionState();
            RebuildTabs();
            ActivateSession(state.Id);
            UpdateViewMode();
            _inputBox.Focus();
        }

        private void CloseSession(string id)
        {
            var state = _sessions.FirstOrDefault(s => s.Id == id);
            if (state == null) return;
            _sessionSource?.CloseSession(id);
            bool wasActive = (state == _activeState);
            RemoveSessionState(state);
            RebuildTabs();
            if (wasActive)
            {
                if (_sessions.Count > 0)
                    ActivateSession(_sessions[_sessions.Count - 1].Id);
                else
                    _activeState = null;
            }
            UpdateViewMode();
            _inputBox.Focus();
        }

        private void ResetSession()
        {
            if (_activeState == null) return;
            _sessionSource?.ResetSession(_activeState.Id);
            _activeState.OutputPanel.Children.Clear();
            _activeState.AssistantBubble = null;
            _activeState.PendingAnswer = "";
            _activeState.PendingBubble = null;
            _activeState.ReasoningPanel = null;
            _activeState.ReasoningHeader = null;
            _activeState.ReasoningRunning = false;
            _activeState.ReasoningCount = 0;
            _activeState.LastStepGlyph = null;
            _activeState.PlanHeader = null;
            _activeState.PlanBox = null;
            _activeState.History.Clear();
            _activeState.HistoryIndex = 0;
            _inputBox.Focus();
        }
    }
}
