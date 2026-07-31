using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace AI.Assistant.Controls
{
    public class AIAssistantControl : UserControl
    {
        private readonly Func<string, string> _commandExecutor;
        private StackPanel _outputPanel;
        private ScrollViewer _scrollViewer;
        private TextBox _inputBox;
        private TextBox _heroInputBox;
        private TextBlock _heroPlaceholder;
        private TextBlock _chatPlaceholder;
        private Grid _heroView;
        private Grid _chatView;
        private int _commandIndex;
        private bool _hasCommands;
        private readonly System.Collections.Generic.List<string> _history;
        private readonly System.Windows.Threading.DispatcherTimer _placeholderTimer;
        private int _placeholderIndex;

        private static readonly SolidColorBrush BgBrush = new SolidColorBrush(Color.FromRgb(0x16, 0x16, 0x16));
        private static readonly SolidColorBrush InputBgBrush = new SolidColorBrush(Color.FromRgb(0x2C, 0x2C, 0x2C));
        private static readonly SolidColorBrush InputBorderBrush = new SolidColorBrush(Color.FromRgb(0x3C, 0x3C, 0x3C));
        private static readonly SolidColorBrush TextBrush = new SolidColorBrush(Color.FromRgb(0xD8, 0xD8, 0xD8));
        private static readonly SolidColorBrush PromptBrush = new SolidColorBrush(Color.FromRgb(0x66, 0x66, 0x66));
        private static readonly SolidColorBrush PlaceholderBrush = new SolidColorBrush(Color.FromRgb(0x6E, 0x6E, 0x6E));
        private static readonly SolidColorBrush DimBrush = new SolidColorBrush(Color.FromRgb(0x7A, 0x7A, 0x7A));
        private static readonly SolidColorBrush ErrorBrush = new SolidColorBrush(Color.FromRgb(0xE5, 0x6E, 0x6E));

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

        public AIAssistantControl(Func<string, string> commandExecutor)
        {
            _commandExecutor = commandExecutor;
            _history = new System.Collections.Generic.List<string>();
            _placeholderTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
            _placeholderTimer.Tick += (s, e) => RotatePlaceholder();
            _placeholderTimer.Start();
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

        private Border MakeInputContainer(TextBox inputBox, out TextBlock placeholderRef)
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

            // --- Hero view: centered title + input ---
            _heroInputBox = MakeInputBox();

            var titleBlock = new TextBlock
            {
                Text = "Altium AI",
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

            _heroView = new Grid { Background = BgBrush };
            _heroView.Children.Add(heroStack);

            // --- Chat view: output + input at bottom ---
            _inputBox = MakeInputBox();

            _outputPanel = new StackPanel { Margin = new Thickness(16, 12, 16, 8) };

            _scrollViewer = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = _outputPanel,
                Background = BgBrush,
                BorderThickness = new Thickness(0)
            };

            var chatInputContainer = MakeInputContainer(_inputBox, out _chatPlaceholder);
            chatInputContainer.Margin = new Thickness(16, 4, 16, 14);
            chatInputContainer.HorizontalAlignment = System.Windows.HorizontalAlignment.Stretch;
            chatInputContainer.MaxWidth = 700;

            _chatView = new Grid { Background = BgBrush, Visibility = Visibility.Collapsed };
            _chatView.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            _chatView.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(_scrollViewer, 0);
            Grid.SetRow(chatInputContainer, 1);
            _chatView.Children.Add(_scrollViewer);
            _chatView.Children.Add(chatInputContainer);

            root.Children.Add(_heroView);
            root.Children.Add(_chatView);

            Content = root;

            Loaded += (s, e) => _heroInputBox.Focus();
        }

        private void ShowChatMode()
        {
            if (_hasCommands) return;
            _hasCommands = true;

            _heroView.Visibility = Visibility.Collapsed;
            _chatView.Visibility = Visibility.Visible;

            _inputBox.Text = _heroInputBox.Text;
            _inputBox.SelectionStart = _inputBox.Text.Length;
            _inputBox.Focus();
        }

        private TextBox ActiveInput => _hasCommands ? _inputBox : _heroInputBox;

        private void OnInputKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                string text = ActiveInput.Text.Trim();
                if (string.IsNullOrEmpty(text)) return;

                e.Handled = true;

                if (!_hasCommands)
                {
                    ShowChatMode();
                    _inputBox.Text = text;
                    _inputBox.SelectionStart = _inputBox.Text.Length;
                }

                string cmd = _inputBox.Text.Trim();
                if (string.IsNullOrEmpty(cmd)) return;

                _history.Add(cmd);
                _commandIndex = _history.Count;

                AddOutputLine($"\u276F {cmd}", PromptBrush);
                _inputBox.Clear();

                ExecuteCommand(cmd);
            }
            else if (e.Key == Key.Up)
            {
                if (!_hasCommands) return;
                if (_commandIndex > 0)
                {
                    _commandIndex--;
                    _inputBox.Text = _history[_commandIndex];
                    _inputBox.SelectionStart = _inputBox.Text.Length;
                }
                e.Handled = true;
            }
            else if (e.Key == Key.Down)
            {
                if (!_hasCommands) return;
                if (_commandIndex < _history.Count - 1)
                {
                    _commandIndex++;
                    _inputBox.Text = _history[_commandIndex];
                }
                else
                {
                    _commandIndex = _history.Count;
                    _inputBox.Clear();
                }
                _inputBox.SelectionStart = _inputBox.Text.Length;
                e.Handled = true;
            }
        }

        private void ExecuteCommand(string cmd)
        {
            if (cmd.Equals("clear", StringComparison.OrdinalIgnoreCase))
            {
                _outputPanel.Children.Clear();
                _inputBox.Focus();
                return;
            }

            try
            {
                string result = _commandExecutor != null ? _commandExecutor(cmd) : "";
                foreach (string line in result.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None))
                    AddOutputLine(line, TextBrush);
            }
            catch (Exception ex)
            {
                AddOutputLine($"Error: {ex.Message}", ErrorBrush);
            }

            ScrollToBottom();
            _inputBox.Focus();
        }

        private void AddOutputLine(string text, Brush brush)
        {
            var tb = new TextBlock
            {
                Text = text,
                Foreground = brush,
                FontFamily = MonoFont,
                FontSize = 13,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 2, 0, 2),
                LineHeight = 20
            };
            _outputPanel.Children.Add(tb);
        }

        public void Log(string message)
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.Invoke(() => Log(message));
                return;
            }
            AddOutputLine($"[{DateTime.Now:HH:mm:ss}] {message}", DimBrush);
            ScrollToBottom();
        }

        private void ScrollToBottom()
        {
            _scrollViewer?.ScrollToBottom();
        }
    }
}
