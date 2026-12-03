using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using AI.Assistant.Controls;
using AI.Assistant.Controls.Behaviors;

namespace AI.Assistant.Controls.ViewModels
{
    /// <summary>
    /// Root view model of the chat panel: owns sessions, commands, the agent menu,
    /// streaming/spinner/placeholder timers and the agent execution loop.
    /// The view (XAML) only binds; no code-behind logic remains in the control.
    /// </summary>
    public sealed class AIAssistantViewModel : ViewModelBase, IDisposable
    {
        private static readonly string[] SpinnerFrames =
        {
            "\u280B", "\u2819", "\u2839", "\u2838", "\u283C", "\u2834", "\u2826", "\u2827", "\u2807", "\u280F"
        };

        private static readonly string[] Placeholders =
        {
            "Ask anything", "Ask me anything", "What are you working on?", "Type a command...",
            "Ask about your design", "How can I help?", "Ask about your PCB", "Describe what you need"
        };

        private readonly Func<string, Func<string, Task>, CancellationToken, Task> _commandExecutor;
        private readonly Func<string, List<ChatAttachment>, Func<string, Task>, CancellationToken, Task> _attachmentExecutor;
        private readonly IAgentProviderSource _agentSource;
        private readonly IAgentSessionSource _sessionSource;
        private readonly Action _openApiKeys;
        private readonly Action _openSettings;
        private readonly Dispatcher _dispatcher;

        private readonly DispatcherTimer _placeholderTimer;
        private readonly DispatcherTimer _spinnerTimer;
        private readonly DispatcherTimer _streamTimer;

        private CancellationTokenSource _cts;
        private string _inputText = "";
        private string _placeholderText = Placeholders[0];
        private string _activeAgentName = "Agent";
        private string _selectedModel;
        private string _modelStatus = "";
        private bool _updatingModels;
        private int _modelsRequest;
        private bool _isRunning;
        private bool _disposed;
        private SessionViewModel _activeSession;
        private int _focusRequest;
        private int _placeholderIndex;
        private int _spinnerIndex;

        public AIAssistantViewModel(
            Func<string, Func<string, Task>, CancellationToken, Task> commandExecutor,
            IAgentProviderSource agentSource = null,
            IAgentSessionSource sessionSource = null,
            Action openApiKeys = null,
            Action openSettings = null,
            Func<string, List<ChatAttachment>, Func<string, Task>, CancellationToken, Task> attachmentExecutor = null)
        {
            _commandExecutor = commandExecutor;
            _attachmentExecutor = attachmentExecutor;
            _agentSource = agentSource;
            _sessionSource = sessionSource;
            _openApiKeys = openApiKeys;
            _openSettings = openSettings;
            _dispatcher = Dispatcher.CurrentDispatcher;

            SendCommand = new RelayCommand(_ => Send(), _ => CanSend());
            NewSessionCommand = new RelayCommand(_ => NewSession());
            ResetSessionCommand = new RelayCommand(_ => ResetSession(), _ => ActiveSession != null && !IsRunning);
            StopCommand = new RelayCommand(_ => StopRunning());
            CopyLastAnswerCommand = new RelayCommand(_ => CopyLastAnswer(), _ => ActiveSession?.CurrentAssistant != null);
            CopyConversationCommand = new RelayCommand(_ => CopyConversation(), _ => ActiveSession?.Items.Count > 0);
            HistoryUpCommand = new RelayCommand(_ => HistoryUp());
            HistoryDownCommand = new RelayCommand(_ => HistoryDown());
            CloseSessionCommand = new RelayCommand(p => CloseSession(p as SessionViewModel));
            ActivateSessionCommand = new RelayCommand(p => ActivateSession(p as SessionViewModel));
            SelectAgentCommand = new RelayCommand(p => SelectAgent(p as string));
            OpenApiKeysCommand = new RelayCommand(_ => OpenApiKeys());
            OpenSettingsCommand = new RelayCommand(_ => OpenSettings());
            OpenRepositoryCommand = new RelayCommand(_ => OpenRepository());
            AttachFilesCommand = new RelayCommand(_ => AttachFiles(), _ => CanAttach);
            PasteAttachmentsCommand = new RelayCommand(_ => PasteAttachments(), _ => CanAttach);
            RemoveAttachmentCommand = new RelayCommand(p => PendingAttachments.Remove(p as ChatAttachment), _ => CanAttach);
            PendingAttachments.CollectionChanged += (s, e) => { OnPropertyChanged(nameof(HasAttachments)); CommandManager.InvalidateRequerySuggested(); };
            SelectModelCommand = new RelayCommand(p => SelectedModel = p as string);

            if (_sessionSource != null)
            {
                foreach (var info in _sessionSource.Sessions)
                {
                    var session = new SessionViewModel(info.Id, info.Name);
                    session.RestoreMessages(info.Messages);
                    Sessions.Add(session);
                }
                foreach (var session in Sessions)
                    if (session.Id == _sessionSource.ActiveSessionId) { ActivateSession(session); break; }
                if (ActiveSession == null && Sessions.Count > 0) ActivateSession(Sessions[0]);
                UpdateViewMode();
            }

            RefreshAgentProfiles();

            // Wire the destructive-tool approval gate to a modal dialog on this panel.
            // Only the panel registers a requester; external hosts can still ask through
            // MCPApprovalMode settings, and headless calls are denied when ask is enabled.
            if (ApprovalBroker.Requester == null)
                ApprovalBroker.Requester = AskApprovalAsync;

            _placeholderTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
            _placeholderTimer.Tick += (s, e) =>
            {
                _placeholderIndex = (_placeholderIndex + 1) % Placeholders.Length;
                PlaceholderText = Placeholders[_placeholderIndex];
            };
            _placeholderTimer.Start();

            // Spinner and stream timers only tick while a run is active (see IsRunning),
            // so they cannot keep the VM alive or burn the UI thread when idle.
            _spinnerTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
            _spinnerTimer.Tick += (s, e) => OnSpinnerTick();

            _streamTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
            _streamTimer.Tick += (s, e) => OnStreamTick();
        }

        public ObservableCollection<SessionViewModel> Sessions { get; } = new ObservableCollection<SessionViewModel>();
        public ObservableCollection<object> MenuItems { get; } = new ObservableCollection<object>();
        public ObservableCollection<string> Models { get; } = new ObservableCollection<string>();
        public string SelectedModel
        {
            get => _selectedModel;
            set
            {
                if (_selectedModel == value) return;
                _selectedModel = value;
                OnPropertyChanged();
                if (!_updatingModels && !string.IsNullOrEmpty(value))
                    (_agentSource as IAgentModelSource)?.SelectModel(_agentSource.ActiveAgentId, value);
            }
        }
        public string ModelStatus
        {
            get => _modelStatus;
            private set { _modelStatus = value; OnPropertyChanged(); }
        }
        public RelayCommand SelectModelCommand { get; private set; }

        public RelayCommand SendCommand { get; }
        public RelayCommand NewSessionCommand { get; }
        public RelayCommand ResetSessionCommand { get; }
        public RelayCommand StopCommand { get; }
        public RelayCommand CopyLastAnswerCommand { get; }
        public RelayCommand CopyConversationCommand { get; }
        public RelayCommand HistoryUpCommand { get; }
        public RelayCommand HistoryDownCommand { get; }
        public RelayCommand CloseSessionCommand { get; }
        public RelayCommand ActivateSessionCommand { get; }
        public RelayCommand SelectAgentCommand { get; }
        public RelayCommand OpenApiKeysCommand { get; }
        public RelayCommand OpenSettingsCommand { get; }
        public RelayCommand OpenRepositoryCommand { get; }
        public string RepositoryUrl => "https://github.com/levinkop/altium-ai-assistant";
        public RelayCommand AttachFilesCommand { get; }
        public RelayCommand PasteAttachmentsCommand { get; }
        public RelayCommand RemoveAttachmentCommand { get; }
        public ObservableCollection<ChatAttachment> PendingAttachments { get; } = new ObservableCollection<ChatAttachment>();
        public bool HasAttachments => PendingAttachments.Count > 0;
        public bool CanAttach => !IsRunning && !_addingAttachments && _attachmentExecutor != null;
        private bool _addingAttachments;
        private string _attachmentNotice = "";
        public string AttachmentNotice
        {
            get => _attachmentNotice;
            private set { _attachmentNotice = value; OnPropertyChanged(); }
        }

        public SessionViewModel ActiveSession
        {
            get => _activeSession;
            private set { _activeSession = value; OnPropertyChanged(); }
        }

        public string InputText
        {
            get => _inputText;
            set
            {
                if (_inputText == value) return;
                _inputText = value ?? "";
                OnPropertyChanged();
                OnPropertyChanged(nameof(CanAttach));
                CommandManager.InvalidateRequerySuggested();
            }
        }

        public string PlaceholderText
        {
            get => _placeholderText;
            private set { _placeholderText = value; OnPropertyChanged(); }
        }

        public bool IsRunning
        {
            get => _isRunning;
            private set
            {
                if (_isRunning == value) return;
                _isRunning = value;
                if (_spinnerTimer != null) _spinnerTimer.IsEnabled = value;
                if (_streamTimer != null) _streamTimer.IsEnabled = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(CanAttach));
                CommandManager.InvalidateRequerySuggested();
            }
        }

        public string ActiveAgentName
        {
            get => _activeAgentName;
            private set { _activeAgentName = value; OnPropertyChanged(); }
        }

        public int FocusRequest
        {
            get => _focusRequest;
            private set { _focusRequest = value; OnPropertyChanged(); }
        }

        public bool HasSessions => Sessions.Count > 0;

        public Visibility HeroVisibility => HasSessions ? Visibility.Collapsed : Visibility.Visible;
        public Visibility ChatVisibility => HasSessions ? Visibility.Visible : Visibility.Collapsed;
        public Visibility AgentSlotVisibility => _agentSource != null ? Visibility.Visible : Visibility.Collapsed;

        // ----- Commands / actions -------------------------------------------------

        private bool HasConnectedModel()
        {
            if (_agentSource == null) return true; // external host manages providers
            return !string.IsNullOrEmpty(_agentSource.ActiveAgentId);
        }

        private bool CanSend() => (!string.IsNullOrWhiteSpace(InputText) || HasAttachments) && !IsRunning && !_addingAttachments && HasConnectedModel();

        private async void Send()
        {
            string cmd = InputText?.Trim();
            if (!CanSend()) return;
            var attachments = PendingAttachments.ToList();
            if (string.IsNullOrEmpty(cmd)) cmd = "Analyze the attached files.";

            if (Sessions.Count == 0)
                NewSession();

            var session = ActiveSession;
            if (session == null) return;

            if (!HasConnectedModel())
            {
                session.AddInfo("No model connected. Use the model menu -> 'Connect API keys...' (or Settings) to add one, then send the request again.");
                return;
            }

            session.History.Add(cmd);
            session.HistoryIndex = session.History.Count;
            InputText = "";
            PendingAttachments.Clear();
            AttachmentNotice = "";
            await RunSessionAsync(session, cmd, attachments);
        }

        private async Task RunSessionAsync(SessionViewModel session, string cmd, List<ChatAttachment> attachments = null)
        {
            if (cmd.Equals("clear", StringComparison.OrdinalIgnoreCase) && (attachments == null || attachments.Count == 0))
            {
                _sessionSource?.ResetSession(session.Id);
                session.Reset();
                return;
            }

            session.SetName(cmd);
            session.ResetRun();
            session.AddUserMessage(cmd, attachments);
            _sessionSource?.SaveSessionDisplay(session.Id, session.Name, session.GetDisplayMessages());
            session.BeginReasoning();

            _cts?.Dispose();
            _cts = new CancellationTokenSource();
            CancellationToken ct = _cts.Token;

            IsRunning = true;
            try
            {
                if (_attachmentExecutor != null)
                    await _attachmentExecutor(cmd, attachments, line => EmitOutput(session, line), ct);
                else if (_commandExecutor != null)
                    await _commandExecutor(cmd, line => EmitOutput(session, line), ct);
            }
            catch (OperationCanceledException)
            {
                session.SetRunError("Stopped.");
            }
            catch (Exception ex)
            {
                session.SetRunError("Error: " + ex.Message);
            }
            finally
            {
                _cts?.Dispose();
                _cts = null;
                IsRunning = false;
            }

            session.CompleteRun();
            _sessionSource?.SaveSessionDisplay(session.Id, session.Name, session.GetDisplayMessages());
        }

        private void NewSession()
        {
            AgentSessionInfo info = _sessionSource != null
                ? _sessionSource.CreateSession()
                : new AgentSessionInfo { Id = Guid.NewGuid().ToString("N"), Name = "Session " + (Sessions.Count + 1) };

            var session = new SessionViewModel(info.Id, info.Name);
            Sessions.Add(session);
            ActivateSession(session);
            UpdateViewMode();
        }

        private void ActivateSession(SessionViewModel session)
        {
            if (session == null) return;
            ActiveSession = session;
            _sessionSource?.ActivateSession(session.Id);
            foreach (var s in Sessions)
                s.IsActive = (s == session);
            FocusRequest++;
        }

        private void CloseSession(SessionViewModel session)
        {
            if (session == null) return;
            _sessionSource?.CloseSession(session.Id);
            int idx = Sessions.IndexOf(session);
            bool wasActive = (session == ActiveSession);
            if (wasActive && IsRunning)
            {
                // Stop the in-flight run so it stops emitting into the removed session.
                try { _cts?.Cancel(); } catch { }
            }
            Sessions.Remove(session);
            if (wasActive)
            {
                if (Sessions.Count > 0)
                {
                    ActivateSession(Sessions[Math.Min(idx, Sessions.Count - 1)]);
                }
                else
                {
                    ActiveSession = null;
                    _cts?.Dispose();
                    _cts = null;
                    IsRunning = false;
                    FocusRequest++;
                }
            }
            UpdateViewMode();
        }

        private void ResetSession()
        {
            if (ActiveSession == null || IsRunning) return;
            _sessionSource?.ResetSession(ActiveSession.Id);
            ActiveSession.Reset();
            FocusRequest++;
        }

        private void StopRunning()
        {
            try { _cts?.Cancel(); } catch (Exception ex) { Catch.Log(ex); }
        }

        private void CopyLastAnswer()
        {
            var message = ActiveSession?.CurrentAssistant;
            if (message == null) return;
            string text = Markdown.ToPlain(message.Markdown);
            if (string.IsNullOrWhiteSpace(text)) return;
            try { Clipboard.SetText(text.TrimEnd('\n', '\r')); } catch (Exception ex) { Catch.Log(ex); }
        }

        private void CopyConversation()
        {
            var session = ActiveSession;
            if (session == null || session.Items.Count == 0) return;
            string text = session.ToPlainText();
            if (string.IsNullOrWhiteSpace(text)) return;
            try { Clipboard.SetText(text.TrimEnd('\n', '\r')); } catch (Exception ex) { Catch.Log(ex); }
        }

        private void HistoryUp()
        {
            var s = ActiveSession;
            if (s == null || s.History.Count == 0) return;
            if (s.HistoryIndex > 0)
            {
                s.HistoryIndex--;
                InputText = s.History[s.HistoryIndex];
            }
        }

        private void HistoryDown()
        {
            var s = ActiveSession;
            if (s == null) return;
            if (s.HistoryIndex < s.History.Count - 1)
            {
                s.HistoryIndex++;
                InputText = s.History[s.HistoryIndex];
            }
            else
            {
                s.HistoryIndex = s.History.Count;
                InputText = "";
            }
        }

        private void SelectAgent(string id)
        {
            if (_agentSource == null) return;
            _agentSource.SelectAgent(id);
            RefreshAgentProfiles();
        }

        private void OpenApiKeys()
        {
            if (_openApiKeys == null) return;
            try { _openApiKeys(); }
            finally { RefreshAgentProfiles(); }
        }

        private void OpenRepository()
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(RepositoryUrl) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                Catch.Log(ex);
                ActiveSession?.AddError("Could not open the repository: " + ex.Message);
            }
        }

        private async void AttachFiles()
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Attach files", Multiselect = true,
                Filter = "Supported files|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff;*.webp;*.pdf;*.docx;*.xlsx;*.pptx;*.txt;*.md;*.csv;*.tsv;*.json;*.xml;*.html;*.htm;*.log;*.yaml;*.yml;*.ini;*.net;*.cir;*.c;*.h;*.cs;*.py|All files|*.*"
            };
            if (dialog.ShowDialog() == true) await AddAttachmentsAsync(dialog.FileNames);
        }

        private async void PasteAttachments()
        {
            string temporary = null;
            try
            {
                if (Clipboard.ContainsFileDropList())
                    await AddAttachmentsAsync(Clipboard.GetFileDropList().Cast<string>().ToArray());
                else if (Clipboard.ContainsImage() || Clipboard.ContainsData("PNG"))
                {
                    var image = Clipboard.GetImage();
                    if (image == null && Clipboard.GetData("PNG") is System.IO.Stream png)
                    {
                        var decoder = System.Windows.Media.Imaging.BitmapDecoder.Create(png,
                            System.Windows.Media.Imaging.BitmapCreateOptions.PreservePixelFormat,
                            System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
                        image = decoder.Frames[0];
                    }
                    if (image == null) throw new InvalidOperationException("Clipboard image could not be read.");
                    if ((long)image.PixelWidth * image.PixelHeight > 40000000)
                        throw new InvalidOperationException("Clipboard image exceeds 40 megapixels.");
                    temporary = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "Clipboard-" + Guid.NewGuid().ToString("N") + ".png");
                    var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
                    encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(image));
                    using (var output = System.IO.File.Create(temporary)) encoder.Save(output);
                    await AddAttachmentsAsync(new[] { temporary });
                }
                else if (Clipboard.ContainsText(TextDataFormat.Rtf))
                {
                    string text = Clipboard.GetText(TextDataFormat.UnicodeText);
                    if (string.IsNullOrWhiteSpace(text)) throw new InvalidOperationException("Clipboard document has no readable text. Copy the file itself instead.");
                    temporary = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "Clipboard-document-" + Guid.NewGuid().ToString("N") + ".txt");
                    System.IO.File.WriteAllText(temporary, text, System.Text.Encoding.UTF8);
                    await AddAttachmentsAsync(new[] { temporary });
                }
            }
            catch (Exception ex) { AttachmentNotice = ex.Message; }
            finally
            {
                if (temporary != null)
                    try { System.IO.File.Delete(temporary); } catch (Exception ex) { Catch.Log(ex); }
            }
        }

        private async Task AddAttachmentsAsync(IEnumerable<string> paths)
        {
            if (!CanAttach) return;
            _addingAttachments = true;
            OnPropertyChanged(nameof(CanAttach));
            CommandManager.InvalidateRequerySuggested();
            var errors = new List<string>();
            try
            {
                AttachmentNotice = "Reading attachments...";
                foreach (string path in paths)
                {
                    if (PendingAttachments.Count >= ChatAttachment.MaxCount)
                    { errors.Add("Up to 8 files can be attached per message."); break; }
                    try { PendingAttachments.Add(await Task.Run(() => ChatAttachment.Import(path))); }
                    catch (Exception ex) { errors.Add(ex.Message); }
                }
                AttachmentNotice = string.Join("\n", errors);
                FocusRequest++;
            }
            finally
            {
                _addingAttachments = false;
                OnPropertyChanged(nameof(CanAttach));
                CommandManager.InvalidateRequerySuggested();
            }
        }

        private void OpenSettings()
        {
            if (_openSettings == null) return;
            try { _openSettings(); }
            finally { RefreshAgentProfiles(); }
        }

        private void RefreshAgentProfiles()
        {
            MenuItems.Clear();
            string activeId = _agentSource?.ActiveAgentId;
            IList<AgentProfileInfo> agents = _agentSource?.Agents;
            if (_agentSource != null)
            {
                if (agents != null)
                {
                    foreach (var a in agents)
                        MenuItems.Add(new AgentMenuItem { Id = a.Id, Name = a.Name, IsActive = (a.Id == activeId) });
                }
                if (agents != null && agents.Count > 0 && (_openApiKeys != null || _openSettings != null))
                    MenuItems.Add(new Separator());
                if (_openApiKeys != null)
                    MenuItems.Add(new AgentMenuItem { Id = null, Name = "Connect API keys...", IsApiKeys = true });
                if (_openSettings != null)
                    MenuItems.Add(new AgentMenuItem { Name = "Settings...", IsSettings = true });
            }

            string name = "Agent";
            if (_agentSource != null)
            {
                if (!string.IsNullOrEmpty(_agentSource.ActiveAgentName))
                    name = _agentSource.ActiveAgentName;
                else if (agents == null || agents.Count == 0)
                    name = "Connect model...";
            }
            if (name.Length > 32)
                name = name.Substring(0, 29) + "...";
            ActiveAgentName = name;
            RefreshModels();
        }

        private async void RefreshModels()
        {
            int request = ++_modelsRequest;
            var source = _agentSource as IAgentModelSource;
            string id = _agentSource?.ActiveAgentId;
            _updatingModels = true;
            Models.Clear();
            string current = source?.ActiveModel;
            if (!string.IsNullOrEmpty(current)) Models.Add(current);
            SelectedModel = current;
            _updatingModels = false;
            if (source == null || string.IsNullOrEmpty(id)) { ModelStatus = "Connect a provider to choose a model."; return; }
            ModelStatus = "Loading models...";
            try
            {
                var models = await source.ListModelsAsync(id);
                if (request != _modelsRequest || _disposed) return;
                _updatingModels = true;
                foreach (var model in models)
                    if (!Models.Contains(model)) Models.Add(model);
                _updatingModels = false;
                ModelStatus = models.Count == 0 ? "No models returned." : "Choose a model.";
            }
            catch (Exception ex)
            {
                if (request == _modelsRequest && !_disposed) ModelStatus = "Could not load models: " + ex.Message;
            }
        }

        // ----- Destructive-action approval ------------------------------------------

        /// <summary>
        /// ApprovalBroker requester: marshals to the panel dispatcher and shows a modal
        /// "Approve AI action?" dialog. Used by the in-panel agent and by external MCP
        /// clients when MCPApprovalMode=ask.
        /// </summary>
        private Task<bool> AskApprovalAsync(string description)
        {
            var tcs = new TaskCompletionSource<bool>();
            try
            {
                _dispatcher.BeginInvoke(new Action(() =>
                {
                    try
                    {
                        bool? ok = ShowApprovalDialog(description);
                        tcs.TrySetResult(ok == true);
                    }
                    catch (Exception ex)
                    {
                        Catch.Log(ex);
                        tcs.TrySetResult(false);
                    }
                }));
            }
            catch (Exception ex)
            {
                Catch.Log(ex);
                tcs.TrySetResult(false);
            }
            return tcs.Task;
        }

        private bool? ShowApprovalDialog(string description)
        {
            var window = new Window
            {
                Title = "AI Assistant \u2014 Approve action?",
                Width = 520,
                Height = 320,
                WindowStartupLocation = WindowStartupLocation.CenterScreen,
                ShowInTaskbar = false,
                ResizeMode = ResizeMode.NoResize,
                WindowStyle = WindowStyle.ToolWindow,
                Topmost = true
            };
            try
            {
                if (Commands.Panel?.PanelForm != null && Commands.Panel.PanelForm.IsHandleCreated)
                {
                    var source = System.Windows.Interop.HwndSource.FromHwnd(Commands.Panel.PanelForm.Handle);
                    if (source?.RootVisual is Window owner)
                        window.Owner = owner;
                }
            }
            catch (Exception ex) { Catch.Log(ex); }

            var text = new TextBlock
            {
                Text = "The agent wants to perform a destructive design action. Approve?\n\n" + description,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(16),
                VerticalAlignment = VerticalAlignment.Stretch
            };

            var approve = new Button { Content = "Approve", Width = 100, Margin = new Thickness(0, 0, 8, 0) };
            var deny = new Button { Content = "Deny", Width = 100, IsCancel = true };
            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(16)
            };
            buttons.Children.Add(approve);
            buttons.Children.Add(deny);

            var panel = new DockPanel();
            DockPanel.SetDock(buttons, Dock.Bottom);
            panel.Children.Add(text);
            panel.Children.Add(buttons);
            window.Content = panel;

            approve.Click += (s, e) => { window.DialogResult = true; };
            approve.Focus();

            return window.ShowDialog();
        }

        // ----- Agent output line protocol -----------------------------------------

        private Task EmitOutput(SessionViewModel session, string line)
        {
            if (_dispatcher.CheckAccess())
            {
                HandleOutputLine(session, line);
                return Task.CompletedTask;
            }

            var tcs = new TaskCompletionSource<object>();
            try
            {
                _dispatcher.BeginInvoke(new Action(() =>
                {
                    try
                    {
                        HandleOutputLine(session, line);
                        tcs.TrySetResult(null);
                    }
                    catch (Exception ex)
                    {
                        tcs.TrySetException(ex);
                    }
                }));
            }
            catch (Exception ex)
            {
                // Dispatcher is shutting down (panel closed mid-run).
                tcs.TrySetException(ex);
            }
            return tcs.Task;
        }

        private void HandleOutputLine(SessionViewModel session, string line)
        {
            string kind, text;
            AgentOutput.Parse(line, out kind, out text);
            switch (kind)
            {
                case AgentOutput.Step:
                    session.AddStep(text);
                    break;
                case AgentOutput.Result:
                    bool stepOk = !text.StartsWith("err:", StringComparison.Ordinal);
                    if (text.StartsWith("ok:", StringComparison.Ordinal))
                        text = text.Substring(3);
                    else if (text.StartsWith("err:", StringComparison.Ordinal))
                        text = text.Substring(4);
                    session.MarkLastStep(stepOk);
                    session.AddStepDetail(text, stepOk);
                    break;
                case AgentOutput.Plan:
                    session.ShowPlan(text);
                    break;
                case AgentOutput.Reasoning:
                    session.AddReasoningLine(text);
                    break;
                case AgentOutput.Info:
                    session.AddReasoningLine(text);
                    break;
                case AgentOutput.Answer:
                    session.FinishReasoning();
                    session.AppendAnswer(text);
                    break;
                case AgentOutput.Final:
                    session.SetFinalAnswer(text);
                    break;
                case AgentOutput.Error:
                    HandleError(session, text);
                    break;
                default:
                    session.AddReasoningLine(text);
                    break;
            }
        }

        private void HandleError(SessionViewModel session, string text)
        {
            session.MarkLastStep(false);
            session.FinishReasoning();
            session.SetRunError(text);
        }

        // ----- Public API used by the host (MCPanelForm) ---------------------------

        public void Log(string message)
        {
            if (_dispatcher.CheckAccess())
                LogCore(message);
            else
                _dispatcher.BeginInvoke(new Action(() => LogCore(message)));
        }

        private void LogCore(string message)
        {
            if (ActiveSession == null)
                NewSession();
            ActiveSession?.AddInfo($"[{DateTime.Now:HH:mm:ss}] {message}");
        }

        // ----- Timers ---------------------------------------------------------------

        private void OnSpinnerTick()
        {
            if (_disposed) return;
            _spinnerIndex = (_spinnerIndex + 1) % SpinnerFrames.Length;
            string frame = SpinnerFrames[_spinnerIndex];
            foreach (var s in Sessions)
                s.UpdateSpinner(frame);
        }

        private void OnStreamTick()
        {
            if (_disposed) return;
            foreach (var s in Sessions)
                s.FlushChunk();
        }

        private void UpdateViewMode()
        {
            OnPropertyChanged(nameof(HasSessions));
            OnPropertyChanged(nameof(HeroVisibility));
            OnPropertyChanged(nameof(ChatVisibility));
        }

        public void Dispose()
        {
            _disposed = true;
            _placeholderTimer?.Stop();
            _spinnerTimer?.Stop();
            _streamTimer?.Stop();
        }
    }
}
