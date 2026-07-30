using System;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using DXP;
using Point = System.Drawing.Point;

namespace AI.Assistant
{
    public class MCPanelForm : ServerPanelForm
    {
        private IContainer components;
        private Button btnStartStop;
        private Label lblStatus;
        private Label lblPort;
        private NumericUpDown nudPort;
        private CheckBox chkAutoStart;
        private Button btnRefresh;
        private RichTextBox rtbLog;
        private Label lblConnections;
        private Timer refreshTimer;
        private StatusStrip statusStrip;
        private ToolStripStatusLabel tsslStatus;
        private TextBox txtCommand;
        private Button btnSend;
        private ListBox lstCommands;

        public MCPanelForm()
        {
            InitializeComponent();
            LoadSettings();
            refreshTimer = new Timer { Interval = 2000 };
            refreshTimer.Tick += (s, e) => UpdateStatus();
            refreshTimer.Start();
        }

        private void InitializeComponent()
        {
            components = new Container();
            btnStartStop = new Button();
            lblStatus = new Label();
            lblPort = new Label();
            nudPort = new NumericUpDown();
            chkAutoStart = new CheckBox();
            btnRefresh = new Button();
            rtbLog = new RichTextBox();
            lblConnections = new Label();
            statusStrip = new StatusStrip();
            tsslStatus = new ToolStripStatusLabel();
            txtCommand = new TextBox();
            btnSend = new Button();
            lstCommands = new ListBox();
            ((ISupportInitialize)nudPort).BeginInit();
            statusStrip.SuspendLayout();
            SuspendLayout();

            btnStartStop.Location = new Point(12, 12);
            btnStartStop.Size = new Size(120, 32);
            btnStartStop.Text = "Start Server";
            btnStartStop.UseVisualStyleBackColor = true;
            btnStartStop.Click += BtnStartStop_Click;

            lblStatus.Location = new Point(140, 18);
            lblStatus.Size = new Size(160, 20);
            lblStatus.Text = "Status: Stopped";
            lblStatus.ForeColor = Color.Red;

            lblPort.Location = new Point(12, 55);
            lblPort.Size = new Size(40, 20);
            lblPort.Text = "Port:";
            lblPort.TextAlign = ContentAlignment.MiddleLeft;

            nudPort.Location = new Point(55, 53);
            nudPort.Size = new Size(70, 22);
            nudPort.Minimum = 1024;
            nudPort.Maximum = 65535;
            nudPort.Value = 9100;

            chkAutoStart.Location = new Point(140, 53);
            chkAutoStart.Size = new Size(100, 24);
            chkAutoStart.Text = "Auto-start";

            btnRefresh.Location = new Point(250, 53);
            btnRefresh.Size = new Size(75, 23);
            btnRefresh.Text = "Refresh";
            btnRefresh.UseVisualStyleBackColor = true;
            btnRefresh.Click += (s, e) => UpdateStatus();

            lblConnections.Location = new Point(12, 85);
            lblConnections.Size = new Size(200, 20);
            lblConnections.Text = "Connections: 0";

            lstCommands.Location = new Point(12, 110);
            lstCommands.Size = new Size(200, 120);
            lstCommands.Items.AddRange(new object[] {
                "analyze_pcb",
                "analyze_schematic",
                "project_status",
                "list_components_pcb",
                "list_components_sch",
                "get_board_info",
                "list_nets",
                "list_layers"
            });

            rtbLog.Location = new Point(220, 110);
            rtbLog.Size = new Size(280, 200);
            rtbLog.ReadOnly = true;
            rtbLog.BackColor = Color.FromArgb(0x1E, 0x1E, 0x2E);
            rtbLog.ForeColor = Color.FromArgb(0xCD, 0xD6, 0xF4);
            rtbLog.Font = new Font("Consolas", 9);
            rtbLog.WordWrap = false;
            rtbLog.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;

            txtCommand.Location = new Point(12, 240);
            txtCommand.Size = new Size(370, 22);
            txtCommand.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { ExecuteCommand(); e.SuppressKeyPress = true; } };

            btnSend.Location = new Point(390, 239);
            btnSend.Size = new Size(60, 23);
            btnSend.Text = "Send";
            btnSend.UseVisualStyleBackColor = true;
            btnSend.Click += (s, e) => ExecuteCommand();

            statusStrip.Items.Add(tsslStatus);
            statusStrip.Location = new Point(0, 310);
            statusStrip.Size = new Size(514, 22);
            statusStrip.SizingGrip = false;

            tsslStatus.Text = "Ready";

            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(514, 332);
            Controls.AddRange(new Control[] {
                btnStartStop, lblStatus, lblPort, nudPort, chkAutoStart,
                btnRefresh, lblConnections, lstCommands, rtbLog, txtCommand, btnSend, statusStrip
            });
            FormBorderStyle = FormBorderStyle.None;
            Name = "AIAssistantPanelForm";
            Text = "AI Assistant";
            ((ISupportInitialize)nudPort).EndInit();
            statusStrip.ResumeLayout(false);
            ResumeLayout(false);
            PerformLayout();
        }

        private void LoadSettings()
        {
            nudPort.Value = MCPSettings.Port;
            chkAutoStart.Checked = MCPSettings.AutoStart;
        }

        private void BtnStartStop_Click(object sender, EventArgs e)
        {
            if (MCPServer.Instance.IsRunning)
            {
                MCPServer.Instance.Stop();
                btnStartStop.Text = "Start Server";
                lblStatus.Text = "Status: Stopped";
                lblStatus.ForeColor = Color.Red;
                Log("Server stopped");
            }
            else
            {
                MCPServer.Instance.Initialize();
                MCPServer.Instance.Start();
                btnStartStop.Text = "Stop Server";
                lblStatus.Text = "Status: Running";
                lblStatus.ForeColor = Color.Green;
                Log($"Server started on port {MCPServer.Instance.Port}");
            }
            UpdateStatus();
        }

        private void UpdateStatus()
        {
            bool running = MCPServer.Instance.IsRunning;
            lblStatus.Text = running ? "Status: Running" : "Status: Stopped";
            lblStatus.ForeColor = running ? Color.Green : Color.Red;
            btnStartStop.Text = running ? "Stop Server" : "Start Server";
            lblConnections.Text = $"Connections: {MCPServer.Instance.ActiveConnections}";
            tsslStatus.Text = running
                ? $"Running on :{MCPServer.Instance.Port} | {MCPServer.Instance.ActiveConnections} clients"
                : "Stopped";
        }

        private void ExecuteCommand()
        {
            string cmd = txtCommand.Text?.Trim();
            if (string.IsNullOrEmpty(cmd)) return;
            txtCommand.Clear();

            Log($"> {cmd}");

            try
            {
                string result = ProcessCommand(cmd);
                Log(result);
            }
            catch (Exception ex)
            {
                Log($"Error: {ex.Message}");
            }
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
                    return string.Join("\n", summary.Select(kv => $"{kv.Key}: {kv.Value}"));

                case "list_components_pcb":
                    var comps = AltiumHelper.ListComponents();
                    if (comps.Count == 0) return "No components found.";
                    return string.Join("\n", comps.Select(c => $"{c["Designator"]}  X={c["X"]}  Y={c["Y"]}"));

                case "list_components_sch":
                    var schComps = AltiumHelper.ListSchematicComponents();
                    if (schComps.Count == 0) return "No schematic components found.";
                    return string.Join("\n", schComps.Select(c => $"{c["Designator"]}  {c["LibReference"]}"));

                case "get_board_info":
                    var info = AltiumHelper.GetBoardInfo();
                    return info.Count == 0 ? "No PCB board open." : Newtonsoft.Json.JsonConvert.SerializeObject(info, Newtonsoft.Json.Formatting.Indented);

                case "list_nets":
                    var netList = AltiumHelper.ListNets();
                    return netList.Count == 0 ? "No nets found." : string.Join("\n", netList.Select(n => n["Name"]));

                case "list_layers":
                    var layerList = AltiumHelper.ListLayers();
                    return layerList.Count == 0 ? "No layers found." : string.Join("\n", layerList.Select(l => l["Name"]));

                default:
                    return "Unknown command. Available: analyze_pcb, analyze_schematic, project_status, list_components_pcb, list_components_sch, get_board_info, list_nets, list_layers";
            }
        }

        public void Log(string message)
        {
            if (rtbLog.InvokeRequired)
            {
                rtbLog.Invoke(new Action<string>(Log), message);
                return;
            }
            string line = $"[{DateTime.Now:HH:mm:ss}] {message}";
            rtbLog.AppendText(line + Environment.NewLine);
            rtbLog.SelectionStart = rtbLog.Text.Length;
            rtbLog.ScrollToCaret();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                refreshTimer?.Stop();
                refreshTimer?.Dispose();
                components?.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
