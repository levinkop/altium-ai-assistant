using System.Collections.ObjectModel;
using System.Windows;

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

    /// <summary>Collapsible reasoning section: a header (spinner / chevron) and the step list.</summary>
    public sealed class ReasoningSection : ViewModelBase
    {
        private bool _expanded;
        private bool _running;
        private string _headerText = "\u25B6 Reasoning";

        public ObservableCollection<StepItem> Steps { get; } = new ObservableCollection<StepItem>();
        public int StepCount { get; set; }

        public bool IsExpanded
        {
            get => _expanded;
            set { if (_expanded != value) { _expanded = value; OnPropertyChanged(); UpdateHeader(); } }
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

        private void UpdateHeader()
        {
            if (IsRunning)
            {
                UpdateSpinner("\u280B");
                return;
            }
            string chevron = IsExpanded ? "\u25BC " : "\u25B6 ";
            HeaderText = chevron + "Reasoning" + (StepCount > 0 ? " (" + StepCount + ")" : "");
        }
    }

    /// <summary>Collapsible plan card shown when the agent emits a step-by-step plan.</summary>
    public sealed class PlanSection : ViewModelBase
    {
        private bool _expanded = true;
        private string _markdown = "";
        private string _headerText = "\u25BC Plan";

        public bool IsExpanded
        {
            get => _expanded;
            set { if (_expanded != value) { _expanded = value; OnPropertyChanged(); UpdateHeader(); } }
        }

        public string Markdown
        {
            get => _markdown;
            set { _markdown = value ?? ""; OnPropertyChanged(); }
        }

        public string HeaderText
        {
            get => _headerText;
            private set { _headerText = value; OnPropertyChanged(); }
        }

        private void UpdateHeader() => HeaderText = IsExpanded ? "\u25BC Plan" : "\u25B6 Plan";
    }

    /// <summary>
    /// Entry in the agent switch menu. <see cref="IsSettings"/> marks the static
    /// "Settings..." entry; the container style uses it to pick the right command.
    /// </summary>
    public sealed class AgentMenuItem : ViewModelBase
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public bool IsActive { get; set; }
        public bool IsSettings { get; set; }
    }
}
