using System;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Text;
using System.Windows;
using System.Windows.Input;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using AI.Assistant.Controls.Behaviors;

namespace AI.Assistant.Controls.ViewModels
{
    /// <summary>
    /// A chat message rendered in the session output (user bubble, assistant answer or info/error line).
    /// The concrete visual is selected by DataTemplate triggers, so the model holds no brushes.
    /// </summary>
    public sealed class MessageItem : ViewModelBase
    {
        public enum MessageKind { User, Assistant, Info, Error }

        private string _text = "";
        private string _markdown = "";

        public MessageKind Kind { get; }
        public System.Collections.Generic.List<ChatAttachment> Attachments { get; set; }

        public string Text
        {
            get => _text;
            set { _text = value ?? ""; OnPropertyChanged(); }
        }

        public string Markdown
        {
            get => _markdown;
            set { _markdown = value ?? ""; OnPropertyChanged(); }
        }

        public bool IsUser => Kind == MessageKind.User;
        public bool IsAssistant => Kind == MessageKind.Assistant;
        public bool IsInfo => Kind == MessageKind.Info || Kind == MessageKind.Error;
        public bool IsError => Kind == MessageKind.Error;

        public MessageItem(MessageKind kind)
        {
            Kind = kind;
        }
    }

    /// <summary>
    /// One reasoning row. Three visual variants, chosen by which flag is set:
    ///  - ToolCall (HasGlyph): status glyph + bold tool name + dim arguments.
    ///  - Detail (IsResult): tool result rendered as a dark code box (JSON pretty-printed).
    ///  - PlainLine (IsPlain): a plain reasoning/info line, no glyph, no box.
    /// Glyph and result-text colors are driven by IsSuccess/IsFailed triggers in XAML.
    /// </summary>
    public sealed class StepItem : ViewModelBase
    {
        private string _glyph = "\u2022";
        private string _text = "";
        private string _displayText;
        private bool _isSuccess;
        private bool _isFailed;
        private bool _hasGlyph = true;
        private Visibility _glyphVisibility = Visibility.Visible;

        public Thickness Indent { get; set; }

        public string Glyph
        {
            get => _glyph;
            set { _glyph = value; OnPropertyChanged(); }
        }

        public string Text
        {
            get => _text;
            set { _text = value ?? ""; OnPropertyChanged(); }
        }

        /// <summary>Text actually rendered for detail rows (pretty-printed JSON when possible).</summary>
        public string DisplayText
        {
            get => _displayText ?? _text;
            set { _displayText = value; OnPropertyChanged(); }
        }

        public string Name { get; set; }
        public string Args { get; set; }

        public bool IsSuccess
        {
            get => _isSuccess;
            set { _isSuccess = value; OnPropertyChanged(); }
        }

        public bool IsFailed
        {
            get => _isFailed;
            set { _isFailed = value; OnPropertyChanged(); }
        }

        public bool HasGlyph
        {
            get => _hasGlyph;
            set
            {
                _hasGlyph = value;
                GlyphVisibility = value ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        public bool IsResult { get; set; }
        public bool IsPlain { get; set; }

        public Visibility GlyphVisibility
        {
            get => _glyphVisibility;
            private set { _glyphVisibility = value; OnPropertyChanged(); }
        }

        /// <summary>Builds a tool-call row from "tool_name(args)" - splits name and arguments.</summary>
        public static StepItem ToolCall(string text)
        {
            var item = new StepItem { Text = text ?? "", HasGlyph = true };
            if (string.IsNullOrEmpty(text)) return item;
            int idx = text.IndexOf('(');
            if (idx > 0)
            {
                item.Name = text.Substring(0, idx).Trim();
                item.Args = text.Substring(idx);
            }
            else
            {
                item.Name = text;
            }
            return item;
        }

        /// <summary>Builds a tool-result row: pretty-printed JSON in a code box, red on failure.</summary>
        public static StepItem Detail(string text, bool ok)
        {
            return new StepItem
            {
                Text = text ?? "",
                DisplayText = TryPrettyJson(text),
                HasGlyph = false,
                IsResult = true,
                Indent = new Thickness(24, 1, 0, 2),
                IsSuccess = ok,
                IsFailed = !ok
            };
        }

        /// <summary>Builds a plain reasoning/info line (no glyph, no box).</summary>
        public static StepItem PlainLine(string text)
        {
            return new StepItem
            {
                Text = text ?? "",
                HasGlyph = false,
                IsPlain = true,
                Indent = new Thickness(0, 1, 0, 2)
            };
        }

        /// <summary>
        /// If the text looks like a JSON document ({..} or [..]), re-indents it so the
        /// reasoning display is readable instead of a single squashed line. Non-JSON text
        /// (plain messages, errors, CSV rows) is returned unchanged.
        /// </summary>
        private static string TryPrettyJson(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            string t = text.TrimStart();
            if (!t.StartsWith("{", StringComparison.Ordinal) && !t.StartsWith("[", StringComparison.Ordinal))
                return text;
            try
            {
                JToken token = JToken.Parse(t);
                if (token.Type == JTokenType.Object || token.Type == JTokenType.Array)
                    return token.ToString(Formatting.Indented);
            }
            catch
            {
                // truncated or invalid JSON - fall back to the raw text
            }
            return text;
        }
    }

    /// <summary>
    /// Reasoning section. Renders as a collapsible block: a dim header line with a
    /// show/hide toggle and a Copy button, and the step list combined into one
    /// selectable RichTextBox so the whole reasoning text can be selected and copied
    /// in a single gesture.
    /// </summary>
    public sealed class ReasoningSection : ViewModelBase
    {
        private bool _running;
        private bool _isExpanded = false;
        private string _headerText = "Reasoning";

        public ReasoningSection()
        {
            Steps.CollectionChanged += OnStepsChanged;
            CopyCommand = new RelayCommand(_ => CopyToClipboard(), _ => Steps.Count > 0);
        }

        public ObservableCollection<StepItem> Steps { get; } = new ObservableCollection<StepItem>();

        private int _stepCount;
        public int StepCount
        {
            get => _stepCount;
            set
            {
                if (_stepCount == value) return;
                _stepCount = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(FullText));
                CommandManager.InvalidateRequerySuggested();
                if (!IsRunning)
                    HeaderText = "Reasoning" + (_stepCount > 0 ? " (" + _stepCount + ")" : "");
            }
        }

        public RelayCommand CopyCommand { get; }

        /// <summary>Whether the step list is currently shown (collapsible via the header toggle).</summary>
        public bool IsExpanded
        {
            get => _isExpanded;
            set { if (_isExpanded != value) { _isExpanded = value; OnPropertyChanged(); } }
        }

        /// <summary>
        /// All reasoning steps flattened into one plain-text block (glyph prefix where a
        /// glyph exists, step text on each line) so it can be copied in a single action.
        /// </summary>
        public string FullText
        {
            get
            {
                var sb = new StringBuilder();
                foreach (StepItem s in Steps)
                {
                    if (s.HasGlyph) sb.Append(s.Glyph).Append(' ');
                    sb.AppendLine(Markdown.ToPlain(s.Text));
                }
                return sb.ToString().TrimEnd('\r', '\n');
            }
        }

        public bool IsRunning
        {
            get => _running;
            set { if (_running != value) { _running = value; OnPropertyChanged(); UpdateHeader(); } }
        }

        public string HeaderText
        {
            get => _headerText;
            private set { _headerText = value; OnPropertyChanged(); }
        }

        public void UpdateSpinner(string frame)
        {
            if (IsRunning)
                HeaderText = frame + " Reasoning\u2026";
        }

        private void OnStepsChanged(object sender, NotifyCollectionChangedEventArgs e)
        {
            OnPropertyChanged(nameof(FullText));
            CommandManager.InvalidateRequerySuggested();
        }

        private void CopyToClipboard()
        {
            string text = FullText;
            if (string.IsNullOrWhiteSpace(text)) return;
            try { Clipboard.SetText(text); } catch (Exception ex) { Catch.Log(ex); }
        }

        private void UpdateHeader()
        {
            if (IsRunning)
            {
                UpdateSpinner("\u280B");
                return;
            }
            HeaderText = "Reasoning" + (StepCount > 0 ? " (" + StepCount + ")" : "");
        }
    }

    /// <summary>
    /// Agent plan card shown when the agent emits a step-by-step plan. Always visible
    /// (no collapse toggle), rendered as plain text for easy selection/copying.
    /// </summary>
    public sealed class PlanSection : ViewModelBase
    {
        private string _markdown = "";

        public string Markdown
        {
            get => _markdown;
            set { _markdown = value ?? ""; OnPropertyChanged(); }
        }
    }

    /// <summary>
    /// Entry in the agent switch menu. <see cref="IsSettings"/> marks the static
    /// "Settings..." entry and <see cref="IsApiKeys"/> the "Connect API keys..."
    /// entry; the container style uses these flags to pick the right command.
    /// </summary>
    public sealed class AgentMenuItem : ViewModelBase
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public bool IsActive { get; set; }
        public bool IsSettings { get; set; }
        public bool IsApiKeys { get; set; }
    }
}
