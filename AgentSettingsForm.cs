using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace AI.Assistant
{
    public class AgentSettingsForm : Form
    {
        private readonly List<AgentProfile> _profiles;
        private ListBox _agentList;
        private TextBox _nameBox;
        private ComboBox _typeBox;
        private TextBox _baseBox;
        private ComboBox _modelBox;
        private TextBox _keyBox;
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
            using (var form = new AgentSettingsForm())
            {
                Form owner = Form.ActiveForm;
                if (owner != null)
                    form.ShowDialog(owner);
                else
                    form.ShowDialog();
            }
        }

        private AgentSettingsForm()
        {
            _profiles = AgentManager.Instance.GetProfiles();
            BuildUi();
            LoadList();
        }

        private void BuildUi()
        {
            Text = "AI Assistant - Agent Settings";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(560, 560);

            _agentList = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false };
            _agentList.SelectedIndexChanged += (s, e) => LoadSelected();

            var listPanel = new Panel { Dock = DockStyle.Top, Height = 210, Padding = new Padding(0, 0, 0, 6) };
            listPanel.Controls.Add(_agentList);

            var btnPanel = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                Height = 42,
                FlowDirection = FlowDirection.RightToLeft,
                Padding = new Padding(0, 6, 0, 6)
            };
            var saveBtn = new Button { Text = "Save", Width = 90, Height = 28 };
            saveBtn.Click += (s, e) => Save();
            var delBtn = new Button { Text = "Delete", Width = 90, Height = 28 };
            delBtn.Click += (s, e) => DeleteAgent();
            var addBtn = new Button { Text = "Add", Width = 90, Height = 28 };
            addBtn.Click += (s, e) => AddAgent();
            btnPanel.Controls.Add(saveBtn);
            btnPanel.Controls.Add(delBtn);
            btnPanel.Controls.Add(addBtn);

            var table = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(0, 4, 0, 4) };
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 160));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            for (int i = 0; i < 5; i++)
                table.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
            table.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            _nameBox = new TextBox { Dock = DockStyle.Fill };
            _typeBox = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };
            _typeBox.Items.Add("OpenAI-compatible");
            _typeBox.Items.Add("Anthropic (Claude)");
            _typeBox.Items.Add("Local (Ollama/LM Studio)");
            _typeBox.Items.Add("OpenCode (Zen/Go)");
            _typeBox.SelectedIndexChanged += (s, e) => OnTypeChanged();
            _baseBox = new TextBox { Dock = DockStyle.Fill };
            _modelBox = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDown };
            _modelBox.Items.AddRange(OpenCodeModels);
            _keyBox = new TextBox { Dock = DockStyle.Fill };

            table.Controls.Add(LabelFor("Name"), 0, 0);
            table.Controls.Add(_nameBox, 1, 0);
            table.Controls.Add(LabelFor("Type"), 0, 1);
            table.Controls.Add(_typeBox, 1, 1);
            table.Controls.Add(LabelFor("Base URL"), 0, 2);
            table.Controls.Add(_baseBox, 1, 2);
            table.Controls.Add(LabelFor("Model"), 0, 3);
            table.Controls.Add(_modelBox, 1, 3);
            table.Controls.Add(LabelFor("API Key (empty for local)"), 0, 4);
            table.Controls.Add(_keyBox, 1, 4);

            var bottom = new Panel { Dock = DockStyle.Fill };
            var hint = new Label
            {
                Text = "OpenCode (Zen): base https://opencode.ai/zen/v1 (e.g. big-pickle).\r\n" +
                       "OpenCode Go: base https://opencode.ai/zen/go/v1 (deepseek-v4-flash, kimi, glm...). API key from opencode.ai/auth.\r\n" +
                       "Local model: choose 'Local (Ollama/LM Studio)' - API key not required.\r\n" +
                       "llama.cpp: http://localhost:8080/v1     Ollama: http://localhost:11434/v1     LM Studio: http://localhost:1234/v1",
                Dock = DockStyle.Top,
                Height = 56,
                ForeColor = Color.DimGray
            };
            var path = new Label
            {
                Text = "Config: " + AgentManager.Instance.ConfigPath,
                Dock = DockStyle.Bottom,
                Height = 22,
                ForeColor = Color.DimGray,
                AutoEllipsis = true
            };
            bottom.Controls.Add(hint);
            bottom.Controls.Add(path);
            table.Controls.Add(bottom, 0, 5);
            table.SetColumnSpan(bottom, 2);

            Controls.Add(table);
            Controls.Add(btnPanel);
            Controls.Add(listPanel);
        }

        private static Label LabelFor(string text)
        {
            return new Label { Text = text, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
        }

        private void LoadList()
        {
            _agentList.Items.Clear();
            foreach (var p in _profiles)
                _agentList.Items.Add(p.Name + "  [" + DisplayType(p) + "]");
            if (_profiles.Count > 0)
            {
                int idx = _profiles.FindIndex(p => p.Id == AgentManager.Instance.ActiveAgentId);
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
                MessageBox.Show("Select an agent to edit first.", "Agent Settings");
                return;
            }
            var p = _profiles[idx];
            p.Name = _nameBox.Text.Trim();
            if (p.Name.Length == 0) p.Name = "Unnamed";
            p.Type = _typeBox.SelectedIndex == 1 ? "anthropic" : "openai";
            p.Base = _baseBox.Text.Trim();
            p.Model = _modelBox.Text.Trim();
            p.Key = _keyBox.Text.Trim();
            AgentManager.Instance.SaveProfiles(_profiles);
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
