using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace AI.Assistant
{
    public class AIAssistantControl : UserControl
    {
        private StackPanel _outputPanel;
        private ScrollViewer _scrollViewer;
        private TextBox _inputBox;
        private int _commandIndex;
        private readonly System.Collections.Generic.List<string> _history;

        private static readonly SolidColorBrush BgBrush = new SolidColorBrush(Color.FromRgb(0x1A, 0x1A, 0x24));
        private static readonly SolidColorBrush InputBgBrush = new SolidColorBrush(Color.FromRgb(0x2E, 0x2E, 0x3E));
        private static readonly SolidColorBrush InputBorderBrush = new SolidColorBrush(Color.FromRgb(0x3E, 0x3E, 0x52));
        private static readonly SolidColorBrush TextBrush = new SolidColorBrush(Color.FromRgb(0xE2, 0xE2, 0xEC));
        private static readonly SolidColorBrush AccentBrush = new SolidColorBrush(Color.FromRgb(0x7A, 0xB8, 0xE8));
        private static readonly SolidColorBrush DimBrush = new SolidColorBrush(Color.FromRgb(0x8A, 0x8A, 0x9E));
        private static readonly SolidColorBrush ErrorBrush = new SolidColorBrush(Color.FromRgb(0xF0, 0x8A, 0x9E));

        public AIAssistantControl()
        {
            _history = new System.Collections.Generic.List<string>();
            BuildUI();
        }

        private void BuildUI()
        {
            var root = new Grid { Background = BgBrush };
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            _outputPanel = new StackPanel { Margin = new Thickness(16, 12, 16, 8) };

            _scrollViewer = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = _outputPanel,
                Background = BgBrush,
                BorderThickness = new Thickness(0)
            };
            Grid.SetRow(_scrollViewer, 0);

            _inputBox = new TextBox
            {
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = TextBrush,
                CaretBrush = AccentBrush,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 14,
                Padding = new Thickness(0),
                VerticalContentAlignment = VerticalAlignment.Center,
                MaxLength = 2000
            };
            _inputBox.KeyDown += OnInputKeyDown;

            var promptText = new TextBlock
            {
                Text = "\u276F",
                Foreground = DimBrush,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 14,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(14, 0, 8, 0)
            };

            var inputInner = new Grid();
            inputInner.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            inputInner.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Grid.SetColumn(promptText, 0);
            Grid.SetColumn(_inputBox, 1);
            inputInner.Children.Add(promptText);
            inputInner.Children.Add(_inputBox);

            var inputContainer = new Border
            {
                Background = InputBgBrush,
                BorderBrush = InputBorderBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Height = 42,
                Child = inputInner
            };

            var inputWrapper = new Grid
            {
                Margin = new Thickness(16, 4, 16, 14),
                HorizontalAlignment = System.Windows.HorizontalAlignment.Stretch,
                MaxWidth = 700
            };
            inputWrapper.Children.Add(inputContainer);

            Grid.SetRow(inputWrapper, 1);

            root.Children.Add(_scrollViewer);
            root.Children.Add(inputWrapper);

            Content = root;

            Loaded += (s, e) => _inputBox.Focus();
        }

        private void OnInputKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                string text = _inputBox.Text.Trim();
                if (string.IsNullOrEmpty(text)) return;

                e.Handled = true;
                _history.Add(text);
                _commandIndex = _history.Count;

                AddOutputLine($"\u276F {text}", AccentBrush);
                _inputBox.Clear();

                ExecuteCommand(text);
            }
            else if (e.Key == Key.Up)
            {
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
            try
            {
                string result = ProcessCommand(cmd);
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

        private string ProcessCommand(string cmd)
        {
            switch (cmd.ToLowerInvariant())
            {
                case "analyze_pcb":
                    var boardInfo = AltiumHelper.GetBoardInfo();
                    if (boardInfo.Count == 0) return "No PCB board open.";
                    var nets = AltiumHelper.ListNets();
                    var layers = AltiumHelper.ListLayers();
                    return $"Board: {boardInfo[0]["BoardName"]}\nComponents: {boardInfo[0]["ComponentCount"]}\nNets: {nets.Count}\nLayers: {layers.Count}";

                case "analyze_schematic":
                    int schCount = AltiumHelper.GetSchComponentCount();
                    return schCount == 0 ? "No schematic components found." : $"Schematic components: {schCount}";

                case "project_status":
                    var summary = AltiumHelper.GetProjectSummary();
                    return string.Join("\n", summary);

                case "list_components_pcb":
                    var comps = AltiumHelper.ListComponents();
                    if (comps.Count == 0) return "No components found.";
                    return string.Join("\n", System.Linq.Enumerable.Select(comps, c => $"{c["Designator"]}  X={c["X"]}  Y={c["Y"]}"));

                case "list_components_sch":
                    var schComps = AltiumHelper.ListSchematicComponents();
                    if (schComps.Count == 0) return "No schematic components found.";
                    return string.Join("\n", System.Linq.Enumerable.Select(schComps, c => $"{c["Designator"]}  {c["LibReference"]}"));

                case "get_board_info":
                    var info = AltiumHelper.GetBoardInfo();
                    return info.Count == 0 ? "No PCB board open." : Newtonsoft.Json.JsonConvert.SerializeObject(info, Newtonsoft.Json.Formatting.Indented);

                case "list_nets":
                    var netList = AltiumHelper.ListNets();
                    return netList.Count == 0 ? "No nets found." : string.Join("\n", System.Linq.Enumerable.Select(netList, n => n["Name"]));

                case "list_layers":
                    var layerList = AltiumHelper.ListLayers();
                    return layerList.Count == 0 ? "No layers found." : string.Join("\n", System.Linq.Enumerable.Select(layerList, l => l["Name"]));

                case "clear":
                    _outputPanel.Children.Clear();
                    return "";

                case "help":
                    return "Commands:\n  analyze_pcb, analyze_schematic, project_status\n  list_components_pcb, list_components_sch\n  get_board_info, list_nets, list_layers\n  clear, help, mcp:start, mcp:stop, mcp:status";

                case "mcp:status":
                    return MCPServer.Instance.IsRunning
                        ? $"Server running on :{MCPServer.Instance.Port} | {MCPServer.Instance.ActiveConnections} clients"
                        : "Server stopped";

                case "mcp:start":
                    if (MCPServer.Instance.IsRunning) return "Server already running.";
                    MCPServer.Instance.Initialize();
                    MCPServer.Instance.Start();
                    return $"Server started on :{MCPServer.Instance.Port}";

                case "mcp:stop":
                    if (!MCPServer.Instance.IsRunning) return "Server not running.";
                    MCPServer.Instance.Stop();
                    return "Server stopped.";

                default:
                    return "Unknown command. Type 'help' for available commands.";
            }
        }

        private void AddOutputLine(string text, Brush brush)
        {
            var tb = new TextBlock
            {
                Text = text,
                Foreground = brush,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 13,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 2, 0, 2),
                LineHeight = 18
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
            if (_scrollViewer != null)
                _scrollViewer.ScrollToBottom();
        }
    }
}
