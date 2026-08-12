using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;

namespace AI.Assistant
{
    /// <summary>
    /// WPF dialog to connect API keys for all known model providers. Each catalog entry
    /// is listed with an enabled checkbox and a masked key field. On Save the enabled
    /// providers (and their keys) are persisted to agents.json, so they are reused for
    /// all subsequent LLM requests. Fresh installs have no models connected by default.
    /// </summary>
    public partial class ApiKeysForm : Window
    {
        private const string XamlResource = "AI.Assistant.Agent.ApiKeysForm.xaml";

        private readonly List<Row> _rows = new List<Row>();
        private StackPanel _rowsHost;
        private Button _saveButton;
        private Button _cancelButton;
        private TextBlock _configPathLabel;

        private sealed class Row
        {
            public KnownProvider Provider;
            public CheckBox Check;
            public PasswordBox Key;
        }

        public static void Open()
        {
            var dialog = new ApiKeysForm();
            try
            {
                var owner = System.Windows.Forms.Form.ActiveForm;
                if (owner != null)
                {
                    new WindowInteropHelper(dialog).Owner = owner.Handle;
                    dialog.WindowStartupLocation = WindowStartupLocation.CenterOwner;
                }
            }
            catch (Exception ex) { Catch.Log(ex); }
            dialog.ShowDialog();
        }

        private ApiKeysForm()
        {
            BuildUi();
            Loaded += (s, e) => BuildRows();
        }

        private void BuildUi()
        {
            Title = "AI Assistant - Connect API keys";
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Width = 720;
            SizeToContent = SizeToContent.Height;
            Background = new SolidColorBrush(Color.FromRgb(0x16, 0x16, 0x16));
            FontFamily = new FontFamily("Consolas");
            FontSize = 12;
            Foreground = new SolidColorBrush(Color.FromRgb(0xD8, 0xD8, 0xD8));

            using (var stream = GetType().Assembly.GetManifestResourceStream(XamlResource))
            {
                if (stream == null)
                    throw new InvalidOperationException("Missing embedded resource: " + XamlResource);
                using (var reader = new StreamReader(stream))
                {
                    var root = (Grid)XamlReader.Parse(reader.ReadToEnd());
                    Resources = root.Resources;
                    Content = root;

                    _rowsHost = (StackPanel)root.FindName("_rowsHost");
                    _saveButton = (Button)root.FindName("_saveButton");
                    _cancelButton = (Button)root.FindName("_cancelButton");
                    _configPathLabel = (TextBlock)root.FindName("_configPathLabel");

                    _saveButton.Click += (s, e) => Save();
                    _cancelButton.Click += (s, e) => { DialogResult = false; Close(); };
                }
            }

            _configPathLabel.Text = "Config: " + App.Agents.ConfigPath +
                "\nKeys are stored in this file as plain text.";
        }

        private void BuildRows()
        {
            var existing = new Dictionary<string, AgentProfile>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in App.Agents.GetProfiles())
                existing[p.Id] = p;

            var white = new SolidColorBrush(Color.FromRgb(0xFF, 0xFF, 0xFF));
            var text = new SolidColorBrush(Color.FromRgb(0xD8, 0xD8, 0xD8));
            var dim = new SolidColorBrush(Color.FromRgb(0x7A, 0x7A, 0x7A));
            var caret = new SolidColorBrush(Color.FromRgb(0xD8, 0xD8, 0xD8));
            var border = new SolidColorBrush(Color.FromRgb(0x3C, 0x3C, 0x3C));
            var bg = new SolidColorBrush(Color.FromRgb(0x2C, 0x2C, 0x2C));
            var sel = new SolidColorBrush(Color.FromRgb(0x1E, 0x66, 0x8B));

            foreach (var prov in KnownProviders.All)
            {
                var check = new CheckBox
                {
                    VerticalAlignment = VerticalAlignment.Center,
                    ToolTip = prov.KeyHint
                };

                var name = new TextBlock
                {
                    Text = prov.Name,
                    Foreground = white,
                    FontFamily = new FontFamily("Consolas"),
                    FontSize = 12,
                    TextWrapping = TextWrapping.Wrap
                };
                var meta = new TextBlock
                {
                    Text = prov.Base + "   " + prov.KeyHint,
                    Foreground = dim,
                    FontFamily = new FontFamily("Consolas"),
                    FontSize = 10,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 2, 0, 0)
                };
                var metaStack = new StackPanel { Margin = new Thickness(0, 2, 12, 2) };
                metaStack.Children.Add(name);
                metaStack.Children.Add(meta);

                var key = new PasswordBox
                {
                    Width = 280,
                    Height = 26,
                    Background = bg,
                    BorderBrush = border,
                    Foreground = text,
                    CaretBrush = caret,
                    SelectionBrush = sel,
                    FontFamily = new FontFamily("Consolas"),
                    FontSize = 12,
                    Padding = new Thickness(6, 3, 6, 3),
                    VerticalContentAlignment = VerticalAlignment.Center,
                    IsEnabled = prov.RequiresKey,
                    ToolTip = prov.RequiresKey ? prov.KeyHint : "No API key required"
                };

                if (existing.TryGetValue(prov.Id, out AgentProfile prof))
                {
                    check.IsChecked = true;
                    key.Password = prof.Key ?? "";
                }

                var grid = new Grid { Margin = new Thickness(0, 4, 0, 4) };
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                Grid.SetColumn(check, 0);
                Grid.SetColumn(metaStack, 1);
                Grid.SetColumn(key, 2);
                grid.Children.Add(check);
                grid.Children.Add(metaStack);
                grid.Children.Add(key);

                _rowsHost.Children.Add(grid);
                _rows.Add(new Row { Provider = prov, Check = check, Key = key });
            }
        }

        private void Save()
        {
            var keys = new Dictionary<string, string>();
            int connected = 0;
            foreach (var row in _rows)
            {
                if (row.Check.IsChecked != true) continue;
                string key = row.Key.Password.Trim();
                if (row.Provider.RequiresKey && string.IsNullOrEmpty(key))
                {
                    MessageBox.Show(this, "Enter an API key for '" + row.Provider.Name +
                        "' or uncheck it.", "Connect API keys",
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                keys[row.Provider.Id] = key;
                connected++;
            }

            try
            {
                App.Agents.ApplyApiKeys(keys);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Failed to save: " + ex.Message, "Connect API keys",
                                MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            DialogResult = true;
            Close();
        }
    }
}
