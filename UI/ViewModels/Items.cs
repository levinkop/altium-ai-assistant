using System;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Text;
using System.Windows;
using System.Windows.Input;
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
    /// One reasoning row: a step (glyph + text) or a detail/info line (no glyph, optional indent).
    /// Glyph color is driven by IsSuccess/IsFailed triggers in XAML.
    /// </summary>
    public sealed class StepItem : ViewModelBase
    {
        private string _glyph = "\u2022";
        private string _text = "";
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

        public Visibility GlyphVisibility
        {
            get => _glyphVisibility;
            private set { _glyphVisibility = value; OnPropertyChanged(); }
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
            CopyCommand = new RelayCommand(_ => CopyToClipboard(), _ => StepCount > 0);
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
