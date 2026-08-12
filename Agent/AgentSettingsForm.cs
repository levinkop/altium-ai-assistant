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
    /// WPF dialog to edit agent profiles. The static layout and dark styles live in
    /// <c>AgentSettingsForm.xaml</c> (embedded resource, loaded at runtime via
    /// <see cref="XamlReader"/>); this code-behind wires events and data.
    /// </summary>
    public partial class AgentSettingsForm : Window
    {
        private const string XamlResource = "AI.Assistant.Agent.AgentSettingsForm.xaml";

        private readonly List<AgentProfile> _profiles;
        private ListBox _agentList;
        private Button _apiKeysButton;
        private Button _addButton;
        private Button _deleteButton;
        private Button _saveButton;
        private TextBox _nameBox;
        private ComboBox _typeBox;
        private TextBox _baseBox;
        private ComboBox _modelBox;
        private TextBox _keyBox;
        private TextBlock _configPathLabel;
        private bool _loading;

        private static readonly string[] OpenCodeModels =
        {
            "big-pickle",
            "kimi-k2.7-code",
            "kimi-k2.6",
            "kimi-k2.5",
            "kimi-k3",
            "deepseek-v4-flash",
            "deepseek-v4-pro",
            "minimax-m3",
            "minimax-m2.7",
            "glm-5.2",
            "glm-5.1",
            "grok-4.5",
            "grok-build-0.1",
            "mimo-v2.5-free",
            "laguna-s-2.1-free",
            "ling-3.0-flash-free",
            "north-mini-code-free",
            "nemotron-3-ultra-free",
            "deepseek-v4-flash-free"
        };

        public static void Open()
        {
            var dialog = new AgentSettingsForm();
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

        private AgentSettingsForm()
        {
            _profiles = App.Agents.GetProfiles();
            BuildUi();
            Loaded += (s, e) => LoadList();
        }

        private void BuildUi()
        {
            Title = "AI Assistant - Agent Settings";
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Width = 560;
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

                    _agentList = (ListBox)root.FindName("_agentList");
                    _apiKeysButton = (Button)root.FindName("_apiKeysButton");
                    _addButton = (Button)root.FindName("_addButton");
                    _deleteButton = (Button)root.FindName("_deleteButton");
                    _saveButton = (Button)root.FindName("_saveButton");
                    _nameBox = (TextBox)root.FindName("_nameBox");
                    _typeBox = (ComboBox)root.FindName("_typeBox");
                    _baseBox = (TextBox)root.FindName("_baseBox");
                    _modelBox = (ComboBox)root.FindName("_modelBox");
                    _keyBox = (TextBox)root.FindName("_keyBox");
                    _configPathLabel = (TextBlock)root.FindName("_configPathLabel");

                    _agentList.SelectionChanged += (s, e) => LoadSelected();
                    _typeBox.SelectionChanged += (s, e) => OnTypeChanged();
                    _apiKeysButton.Click += (s, e) => ApiKeysForm.Open();
                    _addButton.Click += (s, e) => AddAgent();
                    _deleteButton.Click += (s, e) => DeleteAgent();
                    _saveButton.Click += (s, e) => Save();
                }
            }

            _typeBox.Items.Add("OpenAI-compatible");
            _typeBox.Items.Add("Anthropic (Claude)");
            _typeBox.Items.Add("Local (Ollama/LM Studio)");
            _typeBox.Items.Add("OpenCode (Zen/Go)");
            foreach (var m in OpenCodeModels)
                _modelBox.Items.Add(m);
            _configPathLabel.Text = "Config: " + App.Agents.ConfigPath +
                "\nNote: API keys are stored in this file as plain text.";
        }

        private void LoadList()
        {
            _agentList.Items.Clear();
            foreach (var p in _profiles)
                _agentList.Items.Add(p.Name + "  [" + DisplayType(p) + "]");
            if (_profiles.Count > 0)
            {
                int idx = _profiles.FindIndex(p => p.Id == App.Agents.ActiveAgentId);
                _agentList.SelectedIndex = idx >= 0 ? idx : 0;
            }
        }

        private void LoadSelected()
        {
            int idx = _agentList.SelectedIndex;
            if (idx < 0 || idx >= _profiles.Count) return;
            var p = _profiles[idx];
            _loading = true;
            _nameBox.Text = p.Name;
            _typeBox.SelectedIndex = TypeIndex(p);
            _baseBox.Text = p.Base;
            _modelBox.Text = p.Model;
            _keyBox.Text = p.Key;
            _loading = false;
        }

        private static bool IsOpenCode(AgentProfile p)
        {
            return p != null && !string.IsNullOrEmpty(p.Base) &&
                   p.Base.IndexOf("opencode.ai", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool IsLocal(AgentProfile p)
        {
            if (p == null || string.IsNullOrEmpty(p.Base)) return false;
            return p.Base.IndexOf("localhost", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   p.Base.IndexOf("127.0.0.1", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static string DisplayType(AgentProfile p)
        {
            if (IsOpenCode(p)) return "OpenCode";
            if (string.Equals(p.Type, "anthropic", StringComparison.OrdinalIgnoreCase)) return "Claude";
            if (IsLocal(p)) return "Local";
            return "OpenAI";
        }

        private static int TypeIndex(AgentProfile p)
        {
            if (IsOpenCode(p)) return 3;
            if (string.Equals(p.Type, "anthropic", StringComparison.OrdinalIgnoreCase)) return 1;
            if (IsLocal(p)) return 2;
            return 0;
        }

        private void OnTypeChanged()
        {
            if (_loading) return;
            if (_typeBox.SelectedIndex == 2)
            {
                _baseBox.Text = "http://localhost:11434/v1";
                _keyBox.Text = "";
            }
            else if (_typeBox.SelectedIndex == 3)
            {
                _baseBox.Text = "https://opencode.ai/zen/go/v1";
                _modelBox.Text = "deepseek-v4-flash";
                _keyBox.Text = "";
            }
        }

        private void AddAgent()
        {
            _profiles.Add(new AgentProfile
            {
                Id = Guid.NewGuid().ToString("N"),
                Name = "New Agent",
                Type = "openai",
                Base = "https://api.openai.com/v1",
                Key = "",
                Model = "gpt-4o-mini"
            });
            LoadList();
            _agentList.SelectedIndex = _agentList.Items.Count - 1;
            _nameBox.Focus();
            _nameBox.SelectAll();
        }

        private void DeleteAgent()
        {
            int idx = _agentList.SelectedIndex;
            if (idx < 0 || idx >= _profiles.Count) return;
            _profiles.RemoveAt(idx);
            LoadList();
        }

        private void Save()
        {
            int idx = _agentList.SelectedIndex;
            if (idx < 0 || idx >= _profiles.Count)
            {
                MessageBox.Show(this, "Select an agent to edit first.", "Agent Settings",
                                MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            var p = _profiles[idx];
            p.Name = _nameBox.Text.Trim();
            if (p.Name.Length == 0) p.Name = "Unnamed";
            p.Type = TypeName(_typeBox.SelectedIndex);
            p.Base = _baseBox.Text.Trim();
            p.Model = _modelBox.Text.Trim();
            p.Key = _keyBox.Text.Trim();
            App.Agents.SaveProfiles(_profiles);
            DialogResult = true;
            Close();
        }

        private static string TypeName(int typeIndex)
        {
            switch (typeIndex)
            {
                case 1: return "anthropic";
                case 2: return "local";
                case 3: return "opencode";
                default: return "openai";
            }
        }
    }
}
