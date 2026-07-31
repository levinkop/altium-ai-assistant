using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace AI.Assistant.Controls
{
    public class AIAssistantControl : UserControl
    {
        private readonly Func<string, Func<string, Task>, CancellationToken, Task> _commandExecutor;
        private readonly IAgentProviderSource _agentSource;
        private readonly IAgentSessionSource _sessionSource;
        private readonly Action _openAgentSettings;
        private CancellationTokenSource _cts;
        private Button _stopButton;
        private bool _isRunning;
        private Button _agentButton;
        private Button _heroAgentButton;
        private Border _topBar;
        private TextBox _inputBox;
        private TextBox _heroInputBox;
        private TextBlock _heroPlaceholder;
        private TextBlock _chatPlaceholder;
        private Grid _heroView;
        private Grid _chatView;
        private Grid _chatHost;
        private StackPanel _tabBar;
        private Button _newSessionButton;
        private Button _resetButton;
        private readonly System.Windows.Threading.DispatcherTimer _placeholderTimer;
        private readonly System.Windows.Threading.DispatcherTimer _spinnerTimer;
        private readonly System.Windows.Threading.DispatcherTimer _streamTimer;
        private int _placeholderIndex;
        private int _spinnerIndex;
        private readonly List<SessionState> _sessions = new List<SessionState>();
        private SessionState _activeState;

        private static readonly string[] SpinnerFrames = { "\u280B", "\u2819", "\u2839", "\u2838", "\u283C", "\u2834", "\u2826", "\u2827", "\u2807", "\u280F" };

        private sealed class SessionState
        {
            public string Id;
            public string Name;
            public StackPanel OutputPanel;
            public ScrollViewer Scroller;
            public Border TabBorder;
            public Button NameButton;
            public TextBox AssistantBubble;
            public string PendingAnswer;
            public TextBox PendingBubble;
            public StackPanel ReasoningPanel;
            public Button ReasoningHeader;
            public bool ReasoningRunning;
            public int ReasoningCount;
            public bool ReasoningExpanded;
            public TextBlock LastStepGlyph;
            public readonly List<string> History = new List<string>();
            public int HistoryIndex;
        }

        private static readonly SolidColorBrush BgBrush = new SolidColorBrush(Color.FromRgb(0x16, 0x16, 0x16));
        private static readonly SolidColorBrush InputBgBrush = new SolidColorBrush(Color.FromRgb(0x2C, 0x2C, 0x2C));
        private static readonly SolidColorBrush InputBorderBrush = new SolidColorBrush(Color.FromRgb(0x3C, 0x3C, 0x3C));
        private static readonly SolidColorBrush TextBrush = new SolidColorBrush(Color.FromRgb(0xD8, 0xD8, 0xD8));
        private static readonly SolidColorBrush PromptBrush = new SolidColorBrush(Color.FromRgb(0x66, 0x66, 0x66));
        private static readonly SolidColorBrush PlaceholderBrush = new SolidColorBrush(Color.FromRgb(0x6E, 0x6E, 0x6E));
        private static readonly SolidColorBrush DimBrush = new SolidColorBrush(Color.FromRgb(0x7A, 0x7A, 0x7A));
        private static readonly SolidColorBrush HoverBrush = new SolidColorBrush(Color.FromRgb(0x3A, 0x3A, 0x3A));
        private static readonly SolidColorBrush ErrorBrush = new SolidColorBrush(Color.FromRgb(0xE5, 0x6E, 0x6E));
        private static readonly SolidColorBrush OkBrush = new SolidColorBrush(Color.FromRgb(0x6F, 0xC0, 0x6F));
        private static readonly SolidColorBrush UserBubbleBrush = new SolidColorBrush(Color.FromRgb(0x2C, 0x2C, 0x2C));
        private static readonly SolidColorBrush UserTextBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0xFF, 0xFF));
        private static readonly SolidColorBrush TopBarBrush = new SolidColorBrush(Color.FromRgb(0x1C, 0x1C, 0x1C));
        private static readonly SolidColorBrush TopBarBorderBrush = new SolidColorBrush(Color.FromRgb(0x2A, 0x2A, 0x2A));
        private static readonly SolidColorBrush ActiveTabBrush = new SolidColorBrush(Color.FromRgb(0x3A, 0x3A, 0x3A));

        private static readonly LinearGradientBrush TitleGradientBrush = MakeTitleGradient();

        private static readonly DropShadowEffect InputShadow = new DropShadowEffect
        {
            Color = Colors.Black,
            BlurRadius = 10,
            ShadowDepth = 2,
            Direction = 270,
            Opacity = 0.45
        };

        private static LinearGradientBrush MakeTitleGradient()
        {
            var b = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            b.GradientStops.Add(new GradientStop(Color.FromRgb(0x4A, 0x4A, 0x4A), 0.0));
            b.GradientStops.Add(new GradientStop(Color.FromRgb(0x2E, 0x2E, 0x2E), 1.0));
            b.Freeze();
            return b;
        }

        private static ResourceDictionary MakeDarkScrollBarResources()
        {
            const string xaml =
                "<ResourceDictionary xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\">" +
                "<Style TargetType=\"{x:Type ScrollBar}\">" +
                "<Setter Property=\"Background\" Value=\"Transparent\"/>" +
                "<Setter Property=\"Template\">" +
                "<Setter.Value>" +
                "<ControlTemplate TargetType=\"{x:Type ScrollBar}\">" +
                "<Grid Background=\"Transparent\" Width=\"10\">" +
                "<Track x:Name=\"PART_Track\" IsDirectionReversed=\"True\">" +
                "<Track.Thumb>" +
                "<Thumb>" +
                "<Thumb.Template>" +
                "<ControlTemplate TargetType=\"{x:Type Thumb}\">" +
                "<Border x:Name=\"Bd\" Background=\"#3A3A3A\" CornerRadius=\"4\" Margin=\"1\">" +
                "<Border.Style>" +
                "<Style TargetType=\"{x:Type Border}\">" +
                "<Style.Triggers>" +
                "<Trigger Property=\"IsMouseOver\" Value=\"True\">" +
                "<Setter Property=\"Background\" Value=\"#4A4A4A\"/>" +
                "</Trigger>" +
                "</Style.Triggers>" +
                "</Style>" +
                "</Border.Style>" +
                "</Border>" +
                "</ControlTemplate>" +
                "</Thumb.Template>" +
                "</Thumb>" +
                "</Track.Thumb>" +
                "</Track>" +
                "</Grid>" +
                "</ControlTemplate>" +
                "</Setter.Value>" +
                "</Setter>" +
                "</Style>" +
                "</ResourceDictionary>";
            return (ResourceDictionary)XamlReader.Parse(xaml);
        }

        private static readonly string[] Placeholders = new[]
        {
            "Ask anything",
            "Ask me anything",
            "What are you working on?",
            "Type a command...",
            "Try help or analyze_pcb",
            "How can I help?",
            "Ask about your PCB",
            "Type help for commands"
        };

        public AIAssistantControl(
            Func<string, Func<string, Task>, CancellationToken, Task> commandExecutor,
            IAgentProviderSource agentSource = null,
            IAgentSessionSource sessionSource = null,
            Action openAgentSettings = null)
        {
            _commandExecutor = commandExecutor;
            _agentSource = agentSource;
            _sessionSource = sessionSource;
            _openAgentSettings = openAgentSettings;
            _placeholderTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
            _placeholderTimer.Tick += (s, e) => RotatePlaceholder();
            _placeholderTimer.Start();
            _spinnerTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
            _spinnerTimer.Tick += (s, e) => OnSpinnerTick();
            _spinnerTimer.Start();
            _streamTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
            _streamTimer.Tick += (s, e) => OnStreamTick();
            _streamTimer.Start();
            BuildUI();
        }

        private static readonly FontFamily MonoFont = new FontFamily("Corbel");
        private static readonly FontFamily UiFont = new FontFamily("Corbel");
        private static readonly FontFamily TitleFont = new FontFamily("Corbel");

        private void RotatePlaceholder()
        {
            _placeholderIndex = (_placeholderIndex + 1) % Placeholders.Length;
            string text = Placeholders[_placeholderIndex];
            if (_heroPlaceholder != null) _heroPlaceholder.Text = text;
            if (_chatPlaceholder != null) _chatPlaceholder.Text = text;
        }

        private TextBox MakeInputBox()
        {
            var box = new TextBox
            {
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = TextBrush,
                CaretBrush = TextBrush,
                FontFamily = MonoFont,
                FontSize = 14,
                Padding = new Thickness(0),
                VerticalContentAlignment = VerticalAlignment.Center,
                MaxLength = 2000
            };
            box.KeyDown += OnInputKeyDown;
            return box;
        }

        private Border MakeInputContainer(TextBox inputBox, out TextBlock placeholderRef, Button stopButton = null)
        {
            var prompt = new TextBlock
            {
                Text = "\u276F",
                Foreground = PromptBrush,
                FontFamily = MonoFont,
                FontSize = 14,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(14, 0, 8, 0)
            };

            var ph = new TextBlock
            {
                Text = Placeholders[0],
                Foreground = PlaceholderBrush,
                FontFamily = MonoFont,
                FontSize = 14,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Left,
                IsHitTestVisible = false
            };
            placeholderRef = ph;

            var inner = new Grid();
            inner.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            inner.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Grid.SetColumn(prompt, 0);
            Grid.SetColumn(inputBox, 1);
            Grid.SetColumn(ph, 1);
            inner.Children.Add(prompt);
            inner.Children.Add(inputBox);
            inner.Children.Add(ph);

            if (stopButton != null)
            {
                inner.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                Grid.SetColumn(stopButton, 2);
                inner.Children.Add(stopButton);
                stopButton.Margin = new Thickness(6, 0, 10, 0);
                stopButton.VerticalAlignment = VerticalAlignment.Center;
            }

            inputBox.TextChanged += (s, e) => ph.Visibility = string.IsNullOrEmpty(inputBox.Text) ? Visibility.Visible : Visibility.Collapsed;

            return new Border
            {
                Background = InputBgBrush,
                BorderBrush = InputBorderBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Height = 42,
                Effect = InputShadow,
                Child = inner
            };
        }

        private void BuildUI()
        {
            var root = new Grid { Background = BgBrush };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            // --- Top bar: reset + tabs + new session ---
            var topBar = new Border
            {
                Background = TopBarBrush,
                BorderBrush = TopBarBorderBrush,
                BorderThickness = new Thickness(0, 0, 0, 1),
                Height = 36
            };
            _topBar = topBar;

            _resetButton = MakeIconButton("\u21BB", "Reset session");
            _resetButton.Click += (s, e) => ResetSession();
            _newSessionButton = MakeIconButton("+", "New session");
            _newSessionButton.Click += (s, e) => NewSession();

            _tabBar = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4, 0, 4, 0)
            };

            var topDock = new DockPanel { Margin = new Thickness(8, 0, 8, 0), LastChildFill = false };
            DockPanel.SetDock(_resetButton, Dock.Left);
            DockPanel.SetDock(_newSessionButton, Dock.Right);
            topDock.Children.Add(_resetButton);
            topDock.Children.Add(_newSessionButton);
            topDock.Children.Add(_tabBar);

            topBar.Child = topDock;

            // --- Hero view: centered title + input ---
            _heroInputBox = MakeInputBox();

            var titleBlock = new TextBlock
            {
                Text = "AI Assistant",
                Foreground = TitleGradientBrush,
                FontFamily = TitleFont,
                FontSize = 54,
                FontWeight = FontWeights.Bold,
                Opacity = 0.55,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 24)
            };

            var heroInputContainer = MakeInputContainer(_heroInputBox, out _heroPlaceholder);
            heroInputContainer.HorizontalAlignment = System.Windows.HorizontalAlignment.Stretch;
            heroInputContainer.MaxWidth = 600;

            var heroStack = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Stretch,
                MaxWidth = 600,
                Margin = new Thickness(32, 0, 32, 0)
            };
            heroStack.Children.Add(titleBlock);
            heroStack.Children.Add(heroInputContainer);
            if (_agentSource != null)
                heroStack.Children.Add(MakeAgentRow(out _heroAgentButton));

            _heroView = new Grid { Background = BgBrush };
            _heroView.Children.Add(heroStack);

            // --- Chat view: session output host + input at bottom ---
            _inputBox = MakeInputBox();

            _chatHost = new Grid();

            _stopButton = MakeStopButton();
            var chatInputContainer = MakeInputContainer(_inputBox, out _chatPlaceholder, _stopButton);
            chatInputContainer.HorizontalAlignment = System.Windows.HorizontalAlignment.Stretch;
            chatInputContainer.MaxWidth = 700;

            var chatInputArea = new StackPanel
            {
                Margin = new Thickness(16, 4, 16, 10),
                HorizontalAlignment = System.Windows.HorizontalAlignment.Stretch,
                MaxWidth = 700
            };
            chatInputArea.Children.Add(chatInputContainer);
            if (_agentSource != null)
                chatInputArea.Children.Add(MakeAgentRow(out _agentButton));

            _chatView = new Grid { Background = BgBrush, Visibility = Visibility.Collapsed };
            _chatView.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            _chatView.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(_chatHost, 0);
            Grid.SetRow(chatInputArea, 1);
            _chatView.Children.Add(_chatHost);
            _chatView.Children.Add(chatInputArea);

            var contentGrid = new Grid();
            contentGrid.Children.Add(_heroView);
            contentGrid.Children.Add(_chatView);

            Grid.SetRow(topBar, 0);
            Grid.SetRow(contentGrid, 1);
            root.Children.Add(topBar);
            root.Children.Add(contentGrid);

            Content = root;

            Resources = MakeDarkScrollBarResources();
            UpdateAgentButton();
            UpdateViewMode();
            Loaded += (s, e) => _heroInputBox.Focus();
        }

        private TextBox ActiveInput => _sessions.Count > 0 ? _inputBox : _heroInputBox;

        private void UpdateViewMode()
        {
            bool has = _sessions.Count > 0;
            _topBar.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
            _heroView.Visibility = has ? Visibility.Collapsed : Visibility.Visible;
            _chatView.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
            if (_resetButton != null)
                _resetButton.IsEnabled = has;
            if (!has)
            {
                _heroInputBox?.Clear();
                _inputBox?.Clear();
                _heroInputBox?.Focus();
            }
        }

        // ---------- Sessions ----------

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
                Template = MakePlainButtonTemplate()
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
                Template = MakePlainButtonTemplate()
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
            _activeState.History.Clear();
            _activeState.HistoryIndex = 0;
            _inputBox.Focus();
        }

        // ---------- Command input ----------

        private void OnInputKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                string text = ActiveInput.Text.Trim();
                if (string.IsNullOrEmpty(text)) return;
                if (_isRunning) return;

                e.Handled = true;

                if (_sessions.Count == 0)
                {
                    NewSession();
                    _inputBox.Text = text;
                    _inputBox.SelectionStart = _inputBox.Text.Length;
                }

                string cmd = _inputBox.Text.Trim();
                if (string.IsNullOrEmpty(cmd)) return;

                var state = _activeState;
                state.History.Add(cmd);
                state.HistoryIndex = state.History.Count;

                _inputBox.Clear();

                ExecuteCommand(cmd, state);
            }
            else if (e.Key == Key.Up)
            {
                if (_activeState == null) return;
                if (_activeState.HistoryIndex > 0)
                {
                    _activeState.HistoryIndex--;
                    _inputBox.Text = _activeState.History[_activeState.HistoryIndex];
                    _inputBox.SelectionStart = _inputBox.Text.Length;
                }
                e.Handled = true;
            }
            else if (e.Key == Key.Down)
            {
                if (_activeState == null) return;
                if (_activeState.HistoryIndex < _activeState.History.Count - 1)
                {
                    _activeState.HistoryIndex++;
                    _inputBox.Text = _activeState.History[_activeState.HistoryIndex];
                }
                else
                {
                    _activeState.HistoryIndex = _activeState.History.Count;
                    _inputBox.Clear();
                }
                _inputBox.SelectionStart = _inputBox.Text.Length;
                e.Handled = true;
            }
        }

        private async void ExecuteCommand(string cmd, SessionState state)
        {
            if (cmd.Equals("clear", StringComparison.OrdinalIgnoreCase))
            {
                state.OutputPanel.Children.Clear();
                state.AssistantBubble = null;
                state.PendingAnswer = "";
                state.PendingBubble = null;
                state.ReasoningPanel = null;
                state.ReasoningHeader = null;
                state.ReasoningRunning = false;
                state.ReasoningCount = 0;
                state.LastStepGlyph = null;
                _inputBox.Focus();
                return;
            }

            SetSessionName(state, cmd);
            state.AssistantBubble = null;
            state.PendingAnswer = "";
            state.PendingBubble = null;
            state.ReasoningPanel = null;
            state.ReasoningHeader = null;
            AddUserMessage(state, cmd);
            EnsureReasoning(state);

            _cts?.Dispose();
            _cts = new CancellationTokenSource();
            CancellationToken ct = _cts.Token;

            _isRunning = true;
            if (_stopButton != null)
                _stopButton.Visibility = Visibility.Visible;
            try
            {
                if (_commandExecutor != null)
                    await _commandExecutor(cmd, (line) => EmitTo(state, line), ct);
            }
            catch (OperationCanceledException)
            {
                HandleError(state, "Stopped.");
            }
            catch (Exception ex)
            {
                HandleError(state, "Error: " + ex.Message);
            }
            finally
            {
                _isRunning = false;
                if (_stopButton != null)
                    _stopButton.Visibility = Visibility.Collapsed;
                _cts?.Dispose();
                _cts = null;
            }

            FinishReasoning(state);
            ScrollToBottom(state);
            _inputBox.Focus();
        }

        private void StopRunning()
        {
            try { _cts?.Cancel(); } catch { }
        }

        private Task EmitTo(SessionState state, string line)
        {
            if (Dispatcher.CheckAccess())
            {
                HandleOutput(state, line);
                return Task.CompletedTask;
            }

            var tcs = new TaskCompletionSource<object>();
            Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    HandleOutput(state, line);
                    tcs.SetResult(null);
                }
                catch (Exception ex)
                {
                    tcs.SetException(ex);
                }
            }));
            return tcs.Task;
        }

        private void HandleOutput(SessionState state, string line)
        {
            string kind, text;
            AgentOutput.Parse(line, out kind, out text);
            switch (kind)
            {
                case AgentOutput.Step:
                    BeginStep(state, text);
                    break;
                case AgentOutput.Result:
                    FinishStep(state, text);
                    break;
                case AgentOutput.Answer:
                    FinishReasoning(state);
                    AppendAnswer(state, text);
                    break;
                case AgentOutput.Error:
                    HandleError(state, text);
                    break;
                default:
                    EnsureReasoning(state);
                    state.ReasoningPanel.Children.Add(MakeSelectableTextBox(text, Brushes.Transparent, DimBrush));
                    break;
            }
        }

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
                Template = MakeLinkButtonTemplate()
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

        // ---------- Agent provider button ----------

        private UIElement MakeAgentRow(out Button button)
        {
            button = MakeAgentMenuButton();
            button.Margin = new Thickness(0, 6, 2, 0);
            return button;
        }

        private Button MakeAgentMenuButton()
        {
            var btn = new Button
            {
                Background = Brushes.Transparent,
                Foreground = DimBrush,
                FontFamily = UiFont,
                FontSize = 12,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0),
                Cursor = Cursors.Hand,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                Template = MakeAgentTextButtonTemplate()
            };
            btn.Click += (s, e) => OpenAgentMenu(btn);
            return btn;
        }

        private Button MakeStopButton()
        {
            var btn = new Button
            {
                Content = "\u25A0",
                Foreground = ErrorBrush,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                FontFamily = UiFont,
                FontSize = 13,
                Padding = new Thickness(0),
                Width = 22,
                Height = 22,
                Cursor = Cursors.Hand,
                Visibility = Visibility.Collapsed,
                ToolTip = "Stop",
                Template = MakePlainButtonTemplate()
            };
            btn.Click += (s, e) => StopRunning();
            return btn;
        }

        private Button MakeIconButton(string glyph, string tooltip)
        {
            var btn = new Button
            {
                Content = glyph,
                Foreground = TextBrush,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                FontFamily = UiFont,
                FontSize = 14,
                Padding = new Thickness(0),
                Width = 28,
                Height = 24,
                Cursor = Cursors.Hand,
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = tooltip,
                Template = MakePlainButtonTemplate()
            };
            return btn;
        }

        private static ControlTemplate MakePlainButtonTemplate()
        {
            var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
            presenter.SetValue(ContentPresenter.HorizontalAlignmentProperty, System.Windows.HorizontalAlignment.Center);
            presenter.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            var template = new ControlTemplate(typeof(Button)) { VisualTree = presenter };
            template.Seal();
            return template;
        }

        private static ControlTemplate MakePillButtonTemplate()
        {
            var border = new FrameworkElementFactory(typeof(Border));
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(9));
            border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Button.BackgroundProperty));
            border.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Button.BorderBrushProperty));
            border.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Button.BorderThicknessProperty));

            var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
            presenter.SetValue(ContentPresenter.HorizontalAlignmentProperty, System.Windows.HorizontalAlignment.Center);
            presenter.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            presenter.SetValue(ContentPresenter.MarginProperty, new Thickness(10, 3, 10, 3));
            border.AppendChild(presenter);

            var template = new ControlTemplate(typeof(Button)) { VisualTree = border };
            template.Seal();
            return template;
        }

        private static ControlTemplate MakeLinkButtonTemplate()
        {
            var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
            presenter.SetValue(ContentPresenter.HorizontalAlignmentProperty, System.Windows.HorizontalAlignment.Left);
            presenter.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            var template = new ControlTemplate(typeof(Button)) { VisualTree = presenter };
            template.Seal();
            return template;
        }

        private static ControlTemplate MakeAgentTextButtonTemplate()
        {
            var border = new FrameworkElementFactory(typeof(Border));
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
            border.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            border.SetValue(Border.PaddingProperty, new Thickness(8, 2, 8, 2));

            var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
            presenter.SetValue(ContentPresenter.HorizontalAlignmentProperty, System.Windows.HorizontalAlignment.Left);
            presenter.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            border.AppendChild(presenter);

            var template = new ControlTemplate(typeof(Button)) { VisualTree = border };

            var hover = new Trigger { Property = Button.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Border.BackgroundProperty, HoverBrush));
            template.Triggers.Add(hover);

            template.Seal();
            return template;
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

        private static readonly SolidColorBrush SelectionBrushColor = new SolidColorBrush(Color.FromRgb(0x1E, 0x66, 0x8B));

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
