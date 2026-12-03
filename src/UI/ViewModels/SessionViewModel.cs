using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Text;
using System.Windows;
using AI.Assistant.Controls;
using AI.Assistant.Controls.Behaviors;

namespace AI.Assistant.Controls.ViewModels
{
    /// <summary>
    /// View model for a single chat session: the ordered output items (messages,
    /// reasoning and plan sections), streaming answer state and input history.
    /// </summary>
    public sealed class SessionViewModel : ViewModelBase
    {
        private bool _isActive;
        private string _name;
        private string _nameLabel;
        private string _pendingAnswer = "";
        private string _markdown = "";
        private MessageItem _currentAssistant;
        private ReasoningSection _reasoning = new ReasoningSection();
        private PlanSection _plan = new PlanSection();

        public SessionViewModel(string id, string name)
        {
            Id = id;
            Name = name;
        }

        public string Id { get; }
        public string TooltipName => _name;

        /// <summary>Ordered output: MessageItems, ReasoningSection and PlanSection instances.</summary>
        public ObservableCollection<object> Items { get; } = new ObservableCollection<object>();

        public List<string> History { get; } = new List<string>();
        public int HistoryIndex { get; set; }

        public ReasoningSection Reasoning => _reasoning;
        public PlanSection Plan => _plan;
        public MessageItem CurrentAssistant => _currentAssistant;

        public bool IsActive
        {
            get => _isActive;
            set { _isActive = value; OnPropertyChanged(); }
        }

        public string Name
        {
            get => _name;
            set { _name = value; OnPropertyChanged(); UpdateNameLabel(); }
        }

        public string NameLabel
        {
            get => _nameLabel;
            private set { _nameLabel = value; OnPropertyChanged(); }
        }

        private void UpdateNameLabel()
        {
            string t = _name ?? "";
            NameLabel = t.Length > 28 ? t.Substring(0, 27) + "\u2026" : t;
            OnPropertyChanged(nameof(TooltipName));
        }

        public void SetName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return;
            Name = name.Trim();
        }

        public void RestoreMessages(IEnumerable<SessionMessageInfo> messages)
        {
            if (messages == null) return;
            foreach (var message in messages)
            {
                if (message == null) continue;
                if (message.Kind == "user")
                {
                    AddUserMessage(message.Text, message.Attachments);
                    History.Add(message.Text);
                }
                else if (message.Kind == "assistant")
                {
                    _currentAssistant = new MessageItem(MessageItem.MessageKind.Assistant) { Markdown = message.Text };
                    Items.Add(_currentAssistant);
                }
                else if (message.Kind == "error") AddError(message.Text);
                else if (message.Kind == "info") AddInfo(message.Text);
            }
            HistoryIndex = History.Count;
        }

        public List<SessionMessageInfo> GetDisplayMessages()
        {
            var messages = new List<SessionMessageInfo>();
            foreach (var item in Items)
            {
                if (!(item is MessageItem message)) continue;
                messages.Add(new SessionMessageInfo
                {
                    Kind = message.Kind.ToString().ToLowerInvariant(),
                    Text = message.IsAssistant ? message.Markdown : message.Text,
                    Attachments = message.Attachments
                });
            }
            return messages;
        }

        public void AddUserMessage(string text, List<ChatAttachment> attachments = null)
        {
            Items.Add(new MessageItem(MessageItem.MessageKind.User) { Text = text, Attachments = attachments });
        }

        public void AddInfo(string text)
        {
            Items.Add(new MessageItem(MessageItem.MessageKind.Info) { Text = text });
        }

        public void AddError(string text)
        {
            Items.Add(new MessageItem(MessageItem.MessageKind.Error) { Text = text });
        }

        /// <summary>Starts a fresh reasoning section for a new agent run.</summary>
        public void ResetRun()
        {
            _reasoning = new ReasoningSection();
            _plan = new PlanSection();
            _currentAssistant = null;
            _pendingAnswer = "";
            _markdown = "";
        }

        private void EnsureReasoning()
        {
            if (!Items.Contains(_reasoning))
            {
                _reasoning.StepCount = 0;
                _reasoning.Steps.Clear();
                Items.Add(_reasoning);
            }
        }

        public void BeginReasoning()
        {
            EnsureReasoning();
            _reasoning.IsRunning = true;
        }

        public void AddStep(string text)
        {
            EnsureReasoning();
            _reasoning.StepCount++;
            _reasoning.IsRunning = true;
            _reasoning.Steps.Add(StepItem.ToolCall(text));
        }

        public void MarkLastStep(bool ok)
        {
            if (_reasoning.Steps.Count == 0) return;
            var last = _reasoning.Steps[_reasoning.Steps.Count - 1];
            if (!last.HasGlyph) return;
            last.Glyph = ok ? "\u2713" : "\u2717";
            if (ok) last.IsSuccess = true;
            else last.IsFailed = true;
        }

        public void AddStepDetail(string text, bool ok)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            EnsureReasoning();
            _reasoning.Steps.Add(StepItem.Detail(text, ok));
        }

        public void AddReasoningLine(string text)
        {
            EnsureReasoning();
            _reasoning.Steps.Add(StepItem.PlainLine(text));
        }

        public void FinishReasoning()
        {
            _reasoning.IsRunning = false;
            if (_reasoning.Steps.Count == 0)
            {
                Items.Remove(_reasoning);
                _reasoning.Steps.Clear();
            }
        }

        public void ShowPlan(string text)
        {
            Items.Remove(_plan);
            Items.Add(_plan);
            _plan.Markdown = text;
        }

        public void AppendAnswer(string text)
        {
            if (_currentAssistant == null)
            {
                _currentAssistant = new MessageItem(MessageItem.MessageKind.Assistant);
                Items.Add(_currentAssistant);
            }
            _pendingAnswer += text;
        }

        /// <summary>Replaces streamed progress with the authoritative result of the run.</summary>
        public void SetFinalAnswer(string text)
        {
            _pendingAnswer = "";
            _markdown = text ?? "";
            if (_currentAssistant == null)
            {
                _currentAssistant = new MessageItem(MessageItem.MessageKind.Assistant);
                Items.Add(_currentAssistant);
            }
            _currentAssistant.Markdown = _markdown;
        }

        /// <summary>Keeps interrupted output in details and presents the failure as the result.</summary>
        public void SetRunError(string text)
        {
            FlushAll();
            if (_currentAssistant != null)
            {
                if (!string.IsNullOrWhiteSpace(_currentAssistant.Markdown))
                    AddReasoningLine(_currentAssistant.Markdown);
                Items.Remove(_currentAssistant);
                _currentAssistant = null;
            }
            _pendingAnswer = "";
            _markdown = "";
            AddError(text);
        }

        /// <summary>Collapses completed work into its final answer and optional details.</summary>
        public void CompleteRun()
        {
            FlushAll();
            if (Items.Contains(_plan))
            {
                if (!string.IsNullOrWhiteSpace(_plan.Markdown))
                    AddReasoningLine("Plan:\n" + _plan.Markdown);
                Items.Remove(_plan);
            }
            FinishReasoning();
            _reasoning.IsExpanded = false;
        }

        public bool HasPendingAnswer => _currentAssistant != null && !string.IsNullOrEmpty(_pendingAnswer);

        /// <summary>
        /// Builds the whole conversation (user messages, answers, reasoning steps and
        /// the plan) as one plain-text block so it can be copied to the clipboard.
        /// </summary>
        public string ToPlainText()
        {
            var sb = new StringBuilder();
            foreach (object item in Items)
            {
                switch (item)
                {
                    case MessageItem m:
                        switch (m.Kind)
                        {
                            case MessageItem.MessageKind.User:
                                sb.Append("You: ").AppendLine(m.Text);
                                if (m.Attachments != null)
                                    foreach (var attachment in m.Attachments) sb.Append("Attachment: ").AppendLine(attachment.Name);
                                break;
                            case MessageItem.MessageKind.Assistant:
                                sb.AppendLine(Markdown.ToPlain(m.Markdown));
                                break;
                            default:
                                sb.AppendLine(m.Text);
                                break;
                        }
                        break;
                    case ReasoningSection r:
                        foreach (StepItem s in r.Steps)
                            sb.AppendLine(Markdown.ToPlain(s.Text));
                        break;
                    case PlanSection p:
                        sb.AppendLine(Markdown.ToPlain(p.Markdown));
                        break;
                }
                sb.AppendLine();
            }
            return sb.ToString();
        }

        /// <summary>Moves a chunk of the pending answer into the rendered bubble (streaming pacing).</summary>
        public void FlushChunk()
        {
            if (!HasPendingAnswer) return;
            string chunk = TakeChunk(_pendingAnswer, 2, out string rest);
            if (chunk.Length == 0) return;
            _pendingAnswer = rest;
            _markdown += chunk;
            _currentAssistant.Markdown = _markdown;
        }

        /// <summary>Immediately renders the whole remaining pending answer (called when the run finishes).</summary>
        public void FlushAll()
        {
            if (!HasPendingAnswer) return;
            _markdown += _pendingAnswer;
            _pendingAnswer = "";
            _currentAssistant.Markdown = _markdown;
        }

        private static string TakeChunk(string pending, int maxWords, out string rest)
        {
            int count = 0, pos = 0;
            while (pos < pending.Length && count < maxWords)
            {
                int start = pos;
                while (pos < pending.Length && !char.IsWhiteSpace(pending[pos])) pos++;
                if (pos > start) count++;
                else pos++;
            }
            rest = pending.Substring(pos);
            return pending.Substring(0, pos);
        }

        public void UpdateSpinner(string frame) => _reasoning.UpdateSpinner(frame);

        public void Reset()
        {
            Items.Clear();
            _currentAssistant = null;
            _pendingAnswer = "";
            _markdown = "";
            _reasoning = new ReasoningSection();
            _plan = new PlanSection();
            History.Clear();
            HistoryIndex = 0;
        }
    }
}
