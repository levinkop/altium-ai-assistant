using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;

namespace AI.Assistant.Controls
{
    /// <summary>
    /// WPF chat control for the AI Assistant panel: hero mode, sessions and reasoning UI.
    /// The static layout and visual resources live in <c>AIAssistantControl.xaml</c>
    /// (embedded resource, loaded at runtime via <see cref="XamlReader"/>) and the
    /// dynamic parts (tabs, bubbles, reasoning, menus) are built in code-behind.
    /// Split into partial files by concern: <c>Theme</c>, <c>Sessions</c>, <c>Input</c>,
    /// <c>Reasoning</c>, <c>Output</c>, <c>Agents</c>.
    /// </summary>
    public partial class AIAssistantControl : UserControl
    {
        private const string XamlResource = "AI.Assistant.UI.AIAssistantControl.xaml";

        private readonly Func<string, Func<string, Task>, CancellationToken, Task> _commandExecutor;
        private readonly IAgentProviderSource _agentSource;
        private readonly IAgentSessionSource _sessionSource;
        private readonly Action _openAgentSettings;
        private CancellationTokenSource _cts;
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
        private Button _stopButton;
        private Button _chatResetButton;
        private StackPanel _heroAgentSlot;
        private StackPanel _chatAgentSlot;
        private readonly DispatcherTimer _placeholderTimer;
        private readonly DispatcherTimer _spinnerTimer;
        private readonly DispatcherTimer _streamTimer;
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
            public Button PlanHeader;
            public TextBox PlanBox;
            public readonly List<string> History = new List<string>();
            public int HistoryIndex;
        }

        private static readonly string[] Placeholders = new[]
        {
            "Ask anything",
            "Ask me anything",
            "What are you working on?",
            "Type a command...",
            "Ask about your design",
            "How can I help?",
            "Ask about your PCB",
            "Describe what you need"
        };

        private static readonly FontFamily MonoFont = new FontFamily("Corbel");
        private static readonly FontFamily UiFont = new FontFamily("Corbel");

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

            LoadXaml();

            BuildActionBars();

            _placeholderTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
            _placeholderTimer.Tick += (s, e) => RotatePlaceholder();
            _placeholderTimer.Start();
            _spinnerTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
            _spinnerTimer.Tick += (s, e) => OnSpinnerTick();
            _spinnerTimer.Start();
            _streamTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
            _streamTimer.Tick += (s, e) => OnStreamTick();
            _streamTimer.Start();

            UpdateAgentButton();
            UpdateViewMode();
            Loaded += (s, e) => _heroInputBox.Focus();
        }

        private void LoadXaml()
        {
            using (var stream = GetType().Assembly.GetManifestResourceStream(XamlResource))
            {
                if (stream == null)
                    throw new InvalidOperationException("Missing embedded resource: " + XamlResource);
                using (var reader = new StreamReader(stream))
                {
                    var root = (Grid)XamlReader.Parse(reader.ReadToEnd());
                    Content = root;
                    Resources = root.Resources;

                    _topBar = (Border)root.FindName("_topBar");
                    _resetButton = (Button)root.FindName("_resetButton");
                    _newSessionButton = (Button)root.FindName("_newSessionButton");
                    _tabBar = (StackPanel)root.FindName("_tabBar");
                    _heroView = (Grid)root.FindName("_heroView");
                    _heroInputBox = (TextBox)root.FindName("_heroInputBox");
                    _heroPlaceholder = (TextBlock)root.FindName("_heroPlaceholder");
                    _heroAgentSlot = (StackPanel)root.FindName("_heroAgentSlot");
                    _chatView = (Grid)root.FindName("_chatView");
                    _chatHost = (Grid)root.FindName("_chatHost");
                    _inputBox = (TextBox)root.FindName("_inputBox");
                    _chatPlaceholder = (TextBlock)root.FindName("_chatPlaceholder");
                    _stopButton = (Button)root.FindName("_stopButton");
                    _chatAgentSlot = (StackPanel)root.FindName("_chatAgentSlot");

                    _resetButton.Click += OnResetClick;
                    _newSessionButton.Click += OnNewSessionClick;
                    _stopButton.Click += OnStopClick;
                    _heroInputBox.KeyDown += OnInputKeyDown;
                    _inputBox.KeyDown += OnInputKeyDown;
                    _heroInputBox.TextChanged += OnInputTextChanged;
                    _inputBox.TextChanged += OnInputTextChanged;
                }
            }
        }

        private void RotatePlaceholder()
        {
            _placeholderIndex = (_placeholderIndex + 1) % Placeholders.Length;
            string text = Placeholders[_placeholderIndex];
            if (_heroPlaceholder != null) _heroPlaceholder.Text = text;
            if (_chatPlaceholder != null) _chatPlaceholder.Text = text;
        }

        private void OnInputTextChanged(object sender, TextChangedEventArgs e)
        {
            var box = (TextBox)sender;
            TextBlock placeholder = ReferenceEquals(box, _inputBox) ? _chatPlaceholder : _heroPlaceholder;
            if (placeholder != null)
                placeholder.Visibility = string.IsNullOrEmpty(box.Text) ? Visibility.Visible : Visibility.Collapsed;
        }

        private void OnResetClick(object sender, RoutedEventArgs e) => ResetSession();

        private void OnNewSessionClick(object sender, RoutedEventArgs e) => NewSession();

        private void OnStopClick(object sender, RoutedEventArgs e) => StopRunning();

        private TextBox ActiveInput => _sessions.Count > 0 ? _inputBox : _heroInputBox;

        private void UpdateViewMode()
        {
            bool has = _sessions.Count > 0;
            _topBar.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
            _heroView.Visibility = has ? Visibility.Collapsed : Visibility.Visible;
            _chatView.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
            if (_resetButton != null)
                _resetButton.IsEnabled = has;
            if (_chatResetButton != null)
                _chatResetButton.IsEnabled = has;
            if (!has)
            {
                _heroInputBox?.Clear();
                _inputBox?.Clear();
                _heroInputBox?.Focus();
            }
        }
    }
}
