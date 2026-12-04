using System;
using System.Globalization;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using AI.Assistant.Controls.ViewModels;

namespace AI.Assistant.Controls.Behaviors
{
    /// <summary>Intercepts image/file paste while preserving normal text paste.</summary>
    public static class AttachmentPaste
    {
        public static readonly DependencyProperty CommandProperty = DependencyProperty.RegisterAttached(
            "Command", typeof(System.Windows.Input.ICommand), typeof(AttachmentPaste), new PropertyMetadata(null, Changed));
        public static System.Windows.Input.ICommand GetCommand(DependencyObject target) => (System.Windows.Input.ICommand)target.GetValue(CommandProperty);
        public static void SetCommand(DependencyObject target, System.Windows.Input.ICommand value) => target.SetValue(CommandProperty, value);

        private static void Changed(DependencyObject target, DependencyPropertyChangedEventArgs e)
        {
            DataObject.RemovePastingHandler(target, OnPaste);
            if (e.NewValue != null) DataObject.AddPastingHandler(target, OnPaste);
            if (target is UIElement element)
            {
                element.PreviewKeyDown -= OnKeyDown;
                if (e.NewValue != null) element.PreviewKeyDown += OnKeyDown;
            }
        }

        private static void OnKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key != System.Windows.Input.Key.V || System.Windows.Input.Keyboard.Modifiers != System.Windows.Input.ModifierKeys.Control) return;
            try
            {
                if (!Clipboard.ContainsFileDropList() && !Clipboard.ContainsImage() && !Clipboard.ContainsData("PNG") && !Clipboard.ContainsText(TextDataFormat.Rtf)) return;
                e.Handled = true;
                var command = GetCommand((DependencyObject)sender);
                if (command != null && command.CanExecute(null)) command.Execute(null);
            }
            catch (System.Runtime.InteropServices.ExternalException ex) { Catch.Log(ex); }
        }

        private static void OnPaste(object sender, DataObjectPastingEventArgs e)
        {
            if (!(sender is DependencyObject target)) return;
            if (!e.SourceDataObject.GetDataPresent(DataFormats.FileDrop) &&
                !e.SourceDataObject.GetDataPresent(DataFormats.Bitmap) && !e.SourceDataObject.GetDataPresent("PNG") &&
                !e.SourceDataObject.GetDataPresent(DataFormats.Rtf)) return;
            e.CancelCommand();
            var command = GetCommand(target);
            if (command != null && command.CanExecute(null)) command.Execute(null);
        }
    }

    /// <summary>
    /// Renders markdown-ish text (bold runs, `backticks` and *emphasis* stripped) into a
    /// RichTextBox from a bound string. Attached via XAML, so no view code-behind is needed.
    /// </summary>
    public static class Markdown
    {
        public static readonly DependencyProperty TextProperty = DependencyProperty.RegisterAttached(
            "Text", typeof(string), typeof(Markdown), new PropertyMetadata(null, OnTextChanged));
        public static void SetText(DependencyObject o, string v) => o.SetValue(TextProperty, v);
        public static string GetText(DependencyObject o) => (string)o.GetValue(TextProperty);

        public static readonly DependencyProperty FitToWidthProperty = DependencyProperty.RegisterAttached(
            "FitToWidth", typeof(bool), typeof(Markdown), new PropertyMetadata(false, OnFitToWidthChanged));
        public static void SetFitToWidth(DependencyObject o, bool v) => o.SetValue(FitToWidthProperty, v);
        public static bool GetFitToWidth(DependencyObject o) => (bool)o.GetValue(FitToWidthProperty);

        private static void OnTextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is RichTextBox rtb && rtb.Document != null)
                Render(rtb, e.NewValue as string);
        }

        private static void OnFitToWidthChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is RichTextBox rtb)
            {
                if ((bool)e.NewValue) rtb.SizeChanged += OnRtbSizeChanged;
                else rtb.SizeChanged -= OnRtbSizeChanged;
            }
        }

        private static void OnRtbSizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (!(sender is RichTextBox rtb)) return;
            double width = rtb.ActualWidth - 8;
            if (width > 0 && rtb.Document != null && Math.Abs(rtb.Document.PageWidth - width) > 1)
                rtb.Document.PageWidth = width;
        }

        public static void Render(RichTextBox rtb, string markdown)
        {
            var paragraph = new Paragraph();
            AppendRuns(paragraph, markdown ?? "");
            rtb.Document.Blocks.Clear();
            rtb.Document.Blocks.Add(paragraph);
        }

        internal static void AppendRuns(Paragraph paragraph, string markdown)
        {
            int i = 0, n = markdown.Length;
            var plain = new StringBuilder();
            void flush()
            {
                if (plain.Length == 0) return;
                paragraph.Inlines.Add(new Run(plain.ToString()));
                plain.Clear();
            }
            while (i < n)
            {
                char c = markdown[i];
                if (c == '\r')
                {
                    if (i + 1 < n && markdown[i + 1] == '\n') i++;
                    c = '\n';
                }
                if (c == '\n')
                {
                    flush();
                    paragraph.Inlines.Add(new LineBreak());
                    i++;
                    continue;
                }
                if (c == '`')
                {
                    int close = markdown.IndexOf('`', i + 1);
                    if (close > i && markdown.IndexOf('\n', i + 1, close - i - 1) < 0)
                    {
                        flush();
                        paragraph.Inlines.Add(new Run(markdown.Substring(i + 1, close - i - 1)) { FontWeight = FontWeights.Bold });
                        i = close + 1;
                        continue;
                    }
                }
                else if (c == '*' && i + 2 < n && markdown[i + 1] == '*' && markdown[i + 2] == '*')
                {
                    int close = markdown.IndexOf("***", i + 3, StringComparison.Ordinal);
                    if (close > i && markdown.IndexOf('\n', i + 3, close - i - 3) < 0)
                    {
                        flush();
                        paragraph.Inlines.Add(new Run(markdown.Substring(i + 3, close - i - 3)) { FontWeight = FontWeights.Bold });
                        i = close + 3;
                        continue;
                    }
                }
                else if (c == '*' && i + 1 < n && markdown[i + 1] == '*')
                {
                    int close = markdown.IndexOf("**", i + 2, StringComparison.Ordinal);
                    if (close > i && markdown.IndexOf('\n', i + 2, close - i - 2) < 0)
                    {
                        flush();
                        paragraph.Inlines.Add(new Run(markdown.Substring(i + 2, close - i - 2)) { FontWeight = FontWeights.Bold });
                        i = close + 2;
                        continue;
                    }
                }
                else if (c == '*')
                {
                    int close = markdown.IndexOf('*', i + 1);
                    if (close > i && markdown.IndexOf('\n', i + 1, close - i - 1) < 0)
                    {
                        flush();
                        paragraph.Inlines.Add(new Run(markdown.Substring(i + 1, close - i - 1)) { FontWeight = FontWeights.Bold });
                        i = close + 1;
                        continue;
                    }
                }
                plain.Append(c);
                i++;
            }
            flush();
        }

        /// <summary>Returns the plain text content of a markdown string (markup symbols stripped).</summary>
        public static string ToPlain(string markdown)
        {
            if (string.IsNullOrEmpty(markdown)) return markdown;
            var sb = new StringBuilder(markdown.Length);
            for (int i = 0; i < markdown.Length; i++)
            {
                char c = markdown[i];
                if (c == '`' || c == '*') continue;
                sb.Append(c);
            }
            return sb.ToString();
        }
    }

    /// <summary>Displays a conversation in one selectable document.</summary>
    public static class ChatDocument
    {
        public static readonly DependencyProperty SessionProperty = DependencyProperty.RegisterAttached(
            "Session", typeof(SessionViewModel), typeof(ChatDocument), new PropertyMetadata(null, OnSessionChanged));
        public static void SetSession(DependencyObject target, SessionViewModel value) => target.SetValue(SessionProperty, value);
        public static SessionViewModel GetSession(DependencyObject target) => (SessionViewModel)target.GetValue(SessionProperty);

        private static readonly DependencyProperty StateProperty = DependencyProperty.RegisterAttached(
            "State", typeof(State), typeof(ChatDocument));

        private static void OnSessionChanged(DependencyObject target, DependencyPropertyChangedEventArgs e)
        {
            if (!(target is RichTextBox box)) return;
            box.IsDocumentEnabled = true;
            (box.GetValue(StateProperty) as State)?.Dispose();
            var state = new State(box, e.NewValue as SessionViewModel);
            box.SetValue(StateProperty, state);
            state.Refresh();
        }

        private sealed class State : IDisposable
        {
            private readonly RichTextBox _box;
            private readonly SessionViewModel _session;
            private readonly List<INotifyPropertyChanged> _items = new List<INotifyPropertyChanged>();
            private readonly List<INotifyCollectionChanged> _collections = new List<INotifyCollectionChanged>();
            private bool _queued;
            private bool _disposed;
            private int _refreshVersion;
            private bool _scrollToEnd = true;

            public State(RichTextBox box, SessionViewModel session)
            {
                _box = box;
                _session = session;
                _box.Loaded += OnLoaded;
                _box.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(OnScrollChanged));
            }

            public void Dispose()
            {
                _disposed = true;
                _box.Loaded -= OnLoaded;
                _box.RemoveHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(OnScrollChanged));
                Unsubscribe();
            }

            private void OnLoaded(object sender, RoutedEventArgs e) => ScrollToEnd();

            private void OnScrollChanged(object sender, ScrollChangedEventArgs e)
            {
                if (!_scrollToEnd || _disposed || !ReferenceEquals(e.OriginalSource, FindScrollViewer(_box))) return;
                if (e.ExtentHeightChange != 0 || e.ViewportHeightChange != 0) ScrollToEnd();
            }

            private static ScrollViewer FindScrollViewer(DependencyObject parent)
            {
                for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
                {
                    var child = VisualTreeHelper.GetChild(parent, i);
                    if (child is ScrollViewer viewer) return viewer;
                    var nested = FindScrollViewer(child);
                    if (nested != null) return nested;
                }
                return null;
            }

            private void ScrollToEnd()
            {
                if (!_disposed) _box.ScrollToEnd();
            }

            private void Unsubscribe()
            {
                foreach (var item in _items) item.PropertyChanged -= Changed;
                foreach (var collection in _collections) collection.CollectionChanged -= CollectionChanged;
                _items.Clear();
                _collections.Clear();
            }

            private void Watch(INotifyPropertyChanged item) { item.PropertyChanged += Changed; _items.Add(item); }
            private void Watch(INotifyCollectionChanged collection) { collection.CollectionChanged += CollectionChanged; _collections.Add(collection); }
            private void Changed(object sender, PropertyChangedEventArgs e) => Queue();
            private void CollectionChanged(object sender, NotifyCollectionChangedEventArgs e) => Queue();
            private void Queue()
            {
                if (_queued || _disposed) return;
                _queued = true;
                _box.Dispatcher.BeginInvoke(new Action(() => { _queued = false; if (!_disposed) Refresh(); }));
            }

            private Brush Brush(string key) => _box.TryFindResource(key) as Brush ?? _box.Foreground;

            public void Refresh()
            {
                int version = ++_refreshVersion;
                Unsubscribe();
                int start = _box.Document.ContentStart.GetOffsetToPosition(_box.Selection.Start);
                int end = _box.Document.ContentStart.GetOffsetToPosition(_box.Selection.End);
                _scrollToEnd = true;
                var document = new FlowDocument { PagePadding = new Thickness(0), LineHeight = 20 };
                if (_session != null)
                {
                    Watch((INotifyCollectionChanged)_session.Items);
                    foreach (object item in _session.Items)
                    {
                        if (item is MessageItem message)
                        {
                            Watch(message);
                            if (message.IsUser)
                            {
                                var text = new TextBox
                                {
                                    Text = message.Text ?? "",
                                    IsReadOnly = true,
                                    TextWrapping = TextWrapping.Wrap,
                                    Background = Brushes.Transparent,
                                    BorderThickness = new Thickness(0),
                                    Padding = new Thickness(0),
                                    Foreground = Brush("UserTextBrush"),
                                    FontFamily = _box.FontFamily,
                                    FontSize = _box.FontSize
                                };
                                var userContent = new StackPanel();
                                userContent.Children.Add(text);
                                if (message.Attachments != null)
                                    foreach (var attachment in message.Attachments)
                                    {
                                        if (attachment.IsImage && attachment.Preview is System.Windows.Media.Imaging.BitmapSource preview)
                                            userContent.Children.Add(new Image { Source = preview, MaxHeight = 120, MaxWidth = 240,
                                                Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0) });
                                        userContent.Children.Add(new TextBlock { Text = attachment.Description, TextWrapping = TextWrapping.Wrap,
                                            Foreground = Brush("DimBrush"), FontSize = 10, Margin = new Thickness(0, 4, 0, 0) });
                                    }
                                var bubble = new Border
                                {
                                    Background = Brush("UserBubbleBrush"),
                                    CornerRadius = new CornerRadius(10),
                                    Padding = new Thickness(8, 5, 8, 5),
                                    Margin = new Thickness(32, 12, 0, 12),
                                    HorizontalAlignment = HorizontalAlignment.Right,
                                    MaxWidth = 480,
                                    Child = userContent
                                };
                                document.Blocks.Add(new BlockUIContainer(bubble));
                                continue;
                            }
                            var paragraph = new Paragraph { Margin = new Thickness(0, 10, 0, 10) };
                            if (message.IsAssistant)
                            {
                                paragraph.Foreground = Brush("WhiteBrush");
                                Markdown.AppendRuns(paragraph, message.Markdown ?? "");
                            }
                            else
                            {
                                paragraph.Foreground = Brush(message.IsError ? "ErrorBrush" : "DimBrush");
                                paragraph.Inlines.Add(new Run(message.Text));
                            }
                            document.Blocks.Add(paragraph);
                        }
                        else if (item is ReasoningSection reasoning)
                        {
                            Watch(reasoning);
                            Watch((INotifyCollectionChanged)reasoning.Steps);
                            var header = new Paragraph { Margin = new Thickness(0, 4, 0, 2), Foreground = Brush("DimBrush"), FontSize = 10 };
                            var toggle = new Hyperlink(new Run((reasoning.IsExpanded ? "\u25be " : "\u25b8 ") + reasoning.HeaderText))
                            {
                                Foreground = Brush("DimBrush"),
                                TextDecorations = null
                            };
                            toggle.PreviewMouseLeftButtonDown += (s, e) =>
                            {
                                reasoning.IsExpanded = !reasoning.IsExpanded;
                                e.Handled = true;
                            };
                            toggle.Click += (s, e) => reasoning.IsExpanded = !reasoning.IsExpanded;
                            header.Inlines.Add(toggle);
                            document.Blocks.Add(header);
                            foreach (var step in reasoning.Steps)
                            {
                                Watch(step);
                                if (!reasoning.IsExpanded) continue;
                                var paragraph = new Paragraph { Margin = new Thickness(12, 1, 0, 2), FontSize = 11,
                                    Foreground = Brush(step.IsFailed ? "ErrorBrush" : "DimBrush") };
                                if (step.HasGlyph) paragraph.Inlines.Add(new Run(step.Glyph + " ") { FontWeight = FontWeights.Bold });
                                paragraph.Inlines.Add(new Run(step.IsResult ? step.DisplayText : step.Text));
                                document.Blocks.Add(paragraph);
                            }
                        }
                        else if (item is PlanSection plan)
                        {
                            Watch(plan);
                            var paragraph = new Paragraph { Margin = new Thickness(0, 4, 0, 6), Foreground = Brush("PlanBrush") };
                            paragraph.Inlines.Add(new Run("Plan\n") { FontWeight = FontWeights.Bold });
                            Markdown.AppendRuns(paragraph, plan.Markdown ?? "");
                            document.Blocks.Add(paragraph);
                        }
                    }
                }
                _box.Document = document;
                var selectionStart = document.ContentStart.GetPositionAtOffset(start) ?? document.ContentEnd;
                var selectionEnd = document.ContentStart.GetPositionAtOffset(end) ?? document.ContentEnd;
                _box.Selection.Select(selectionStart, selectionEnd);
                _box.UpdateLayout();
                ScrollToEnd();
                _box.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ContextIdle, new Action(() =>
                {
                    if (_disposed || version != _refreshVersion) return;
                    ScrollToEnd();
                    _scrollToEnd = false;
                }));
            }
        }
    }

    /// <summary>Scrolls a ScrollViewer to the end whenever its content extent grows.</summary>
    public static class AutoScroll
    {
        public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
            "Enabled", typeof(bool), typeof(AutoScroll), new PropertyMetadata(false, OnEnabledChanged));
        public static void SetEnabled(DependencyObject o, bool v) => o.SetValue(EnabledProperty, v);
        public static bool GetEnabled(DependencyObject o) => (bool)o.GetValue(EnabledProperty);

        private static void OnEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is ScrollViewer sv)
            {
                sv.ScrollChanged -= OnScrollChanged;
                if ((bool)e.NewValue) sv.ScrollChanged += OnScrollChanged;
            }
        }

        private static void OnScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            if (e.ExtentHeightChange > 0)
                ((ScrollViewer)sender).ScrollToEnd();
        }
    }

    /// <summary>
    /// Applies TextBoxBase-only members (IsReadOnly, IsReadOnlyCaretVisible, SelectionBrush,
    /// CaretBrush) to a TextBox/RichTextBox at runtime instead of in XAML. Needed because
    /// Altium Designer's panel hosting substitutes the standard WPF TextBox for its own
    /// Altium.Controls.Wpf.TextBox while parsing panel XAML, and that substituted type's
    /// XAML schema rejects inherited TextBoxBase members as "unknown member" at parse time.
    /// The runtime object is still a real System.Windows.Controls.TextBoxBase subclass, so
    /// applying the members in code works in every Altium version and in plain WPF.
    /// </summary>
    public static class ReadOnlyText
    {
        public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
            "Enabled", typeof(bool), typeof(ReadOnlyText), new PropertyMetadata(false, OnChanged));
        public static void SetEnabled(DependencyObject o, bool v) => o.SetValue(EnabledProperty, v);
        public static bool GetEnabled(DependencyObject o) => (bool)o.GetValue(EnabledProperty);

        public static readonly DependencyProperty SelectionBrushProperty = DependencyProperty.RegisterAttached(
            "SelectionBrush", typeof(Brush), typeof(ReadOnlyText), new PropertyMetadata(null, OnChanged));
        public static void SetSelectionBrush(DependencyObject o, Brush v) => o.SetValue(SelectionBrushProperty, v);
        public static Brush GetSelectionBrush(DependencyObject o) => (Brush)o.GetValue(SelectionBrushProperty);

        public static readonly DependencyProperty CaretBrushProperty = DependencyProperty.RegisterAttached(
            "CaretBrush", typeof(Brush), typeof(ReadOnlyText), new PropertyMetadata(null, OnChanged));
        public static void SetCaretBrush(DependencyObject o, Brush v) => o.SetValue(CaretBrushProperty, v);
        public static Brush GetCaretBrush(DependencyObject o) => (Brush)o.GetValue(CaretBrushProperty);

        private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is TextBoxBase tb)
            {
                tb.Loaded -= OnLoaded;
                if (GetEnabled(tb) || GetSelectionBrush(tb) != null || GetCaretBrush(tb) != null)
                {
                    tb.Loaded += OnLoaded;
                    if (tb.IsLoaded) Apply(tb);
                }
            }
        }

        private static void OnLoaded(object sender, RoutedEventArgs e)
        {
            if (sender is TextBoxBase tb) Apply(tb);
        }

        private static void Apply(TextBoxBase tb)
        {
            if (GetEnabled(tb))
            {
                tb.IsReadOnly = true;
                tb.IsReadOnlyCaretVisible = false;
            }
            var selectionBrush = GetSelectionBrush(tb);
            if (selectionBrush != null) tb.SelectionBrush = selectionBrush;
            var caretBrush = GetCaretBrush(tb);
            if (caretBrush != null) tb.CaretBrush = caretBrush;
        }
    }

    /// <summary>Focuses an element on load and/or whenever a bound trigger value changes.</summary>
    public static class Focus
    {
        public static readonly DependencyProperty OnLoadProperty = DependencyProperty.RegisterAttached(
            "OnLoad", typeof(bool), typeof(Focus), new PropertyMetadata(false, OnLoadChanged));
        public static void SetOnLoad(DependencyObject o, bool v) => o.SetValue(OnLoadProperty, v);
        public static bool GetOnLoad(DependencyObject o) => (bool)o.GetValue(OnLoadProperty);

        public static readonly DependencyProperty OnProperty = DependencyProperty.RegisterAttached(
            "On", typeof(object), typeof(Focus), new PropertyMetadata(null, OnTriggerChanged));
        public static void SetOn(DependencyObject o, object v) => o.SetValue(OnProperty, v);
        public static object GetOn(DependencyObject o) => o.GetValue(OnProperty);

        private static void OnLoadChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is FrameworkElement el)
            {
                el.Loaded -= OnLoaded;
                if ((bool)e.NewValue)
                    el.Loaded += OnLoaded;
            }
        }

        private static void OnLoaded(object sender, RoutedEventArgs e)
        {
            ((FrameworkElement)sender).Focus();
        }

        private static void OnTriggerChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is UIElement el && e.NewValue != null)
                el.Focus();
        }
    }

    /// <summary>Opens the element's ContextMenu on a left click (used for the agent menu).</summary>
    public static class ContextMenuBehavior
    {
        public static readonly DependencyProperty OpenOnClickProperty = DependencyProperty.RegisterAttached(
            "OpenOnClick", typeof(bool), typeof(ContextMenuBehavior), new PropertyMetadata(false, OnOpenOnClickChanged));
        public static void SetOpenOnClick(DependencyObject o, bool v) => o.SetValue(OpenOnClickProperty, v);
        public static bool GetOpenOnClick(DependencyObject o) => (bool)o.GetValue(OpenOnClickProperty);

        private static void OnOpenOnClickChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is Button b)
            {
                b.Click -= OnOpen;
                if ((bool)e.NewValue) b.Click += OnOpen;
            }
        }

        private static void OnOpen(object sender, RoutedEventArgs e)
        {
            if (sender is Button b && b.ContextMenu != null)
            {
                b.ContextMenu.PlacementTarget = b;
                b.ContextMenu.IsOpen = true;
            }
        }
    }

    /// <summary>
    /// Applies the agent-menu <see cref="MenuItem"/> style only to <see cref="AgentMenuItem"/>
    /// items and leaves <see cref="Separator"/> containers unstyled. Required because a
    /// ContextMenu.ItemContainerStyle targeting MenuItem throws when applied to a Separator.
    /// </summary>
    public sealed class AgentMenuStyleSelector : StyleSelector
    {
        public Style ItemStyle { get; set; }

        public override Style SelectStyle(object item, DependencyObject container)
        {
            return item is AgentMenuItem ? ItemStyle : null;
        }
    }

    /// <summary>
    /// Attaches a per-element "Copy" context menu to a TextBox/RichTextBox. On right-click,
    /// selects all text first if nothing is selected, so "Copy" copies the whole content.
    /// </summary>
    public static class CopyContext
    {
        public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
            "Enabled", typeof(bool), typeof(CopyContext), new PropertyMetadata(false, OnEnabledChanged));
        public static void SetEnabled(DependencyObject o, bool v) => o.SetValue(EnabledProperty, v);
        public static bool GetEnabled(DependencyObject o) => (bool)o.GetValue(EnabledProperty);

        private static void OnEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (!(d is Control c)) return;
            if ((bool)e.NewValue)
            {
                var menu = new ContextMenu();
                menu.Items.Add(new MenuItem
                {
                    Header = "Copy",
                    Command = ApplicationCommands.Copy,
                    CommandTarget = c
                });
                c.ContextMenu = menu;
                c.PreviewMouseRightButtonUp += OnRightUp;
            }
            else
            {
                c.ContextMenu = null;
                c.PreviewMouseRightButtonUp -= OnRightUp;
            }
        }

        private static void OnRightUp(object sender, MouseButtonEventArgs e)
        {
            if (sender is RichTextBox rt)
            {
                if (rt.Selection.IsEmpty) rt.SelectAll();
            }
            else if (sender is TextBox t)
            {
                if (t.SelectionLength == 0) t.SelectAll();
            }
        }
    }

    /// <summary>
    /// Terminal-style prompt history for a multi-line input TextBox: Up/Down recall the
    /// previous/next history entry ONLY while the input is empty. When there is any text
    /// the keys are left to the TextBox for caret navigation. Attached via XAML.
    /// </summary>
    public static class HistoryKeys
    {
        public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
            "Enabled", typeof(bool), typeof(HistoryKeys), new PropertyMetadata(false, OnEnabledChanged));
        public static void SetEnabled(DependencyObject o, bool v) => o.SetValue(EnabledProperty, v);
        public static bool GetEnabled(DependencyObject o) => (bool)o.GetValue(EnabledProperty);

        private static void OnEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (!(d is TextBox tb)) return;
            if ((bool)e.NewValue) tb.PreviewKeyDown += OnPreviewKeyDown;
            else tb.PreviewKeyDown -= OnPreviewKeyDown;
        }

        private static void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (!(sender is TextBox tb)) return;
            if (e.Key != Key.Up && e.Key != Key.Down) return;
            if (!string.IsNullOrEmpty(tb.Text)) return;

            if (tb.DataContext is AIAssistantViewModel vm)
            {
                var command = e.Key == Key.Up ? vm.HistoryUpCommand : vm.HistoryDownCommand;
                if (command != null && command.CanExecute(null))
                {
                    command.Execute(null);
                    e.Handled = true;
                }
            }
        }
    }

    /// <summary>
    /// Scales a TextBlock's FontSize proportionally to the available width so the title
    /// shrinks when the panel is resized narrower and never exceeds its base size. The
    /// scale reference is <see cref="ReferenceWidthProperty"/> - the design slot width at
    /// which the font equals <see cref="BaseFontSizeProperty"/>; below it the font scales
    /// down, floored at <see cref="MinFontSizeProperty"/>. Used for the hero title which
    /// otherwise overflows the panel when it is narrow.
    /// </summary>
    public static class FitTitle
    {
        public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
            "Enabled", typeof(bool), typeof(FitTitle), new PropertyMetadata(false, OnEnabledChanged));
        public static void SetEnabled(DependencyObject o, bool v) => o.SetValue(EnabledProperty, v);
        public static bool GetEnabled(DependencyObject o) => (bool)o.GetValue(EnabledProperty);

        public static readonly DependencyProperty BaseFontSizeProperty = DependencyProperty.RegisterAttached(
            "BaseFontSize", typeof(double), typeof(FitTitle), new PropertyMetadata(80.0));
        public static void SetBaseFontSize(DependencyObject o, double v) => o.SetValue(BaseFontSizeProperty, v);
        public static double GetBaseFontSize(DependencyObject o) => (double)o.GetValue(BaseFontSizeProperty);

        public static readonly DependencyProperty MinFontSizeProperty = DependencyProperty.RegisterAttached(
            "MinFontSize", typeof(double), typeof(FitTitle), new PropertyMetadata(24.0));
        public static void SetMinFontSize(DependencyObject o, double v) => o.SetValue(MinFontSizeProperty, v);
        public static double GetMinFontSize(DependencyObject o) => (double)o.GetValue(MinFontSizeProperty);

        public static readonly DependencyProperty ReferenceWidthProperty = DependencyProperty.RegisterAttached(
            "ReferenceWidth", typeof(double), typeof(FitTitle), new PropertyMetadata(600.0));
        public static void SetReferenceWidth(DependencyObject o, double v) => o.SetValue(ReferenceWidthProperty, v);
        public static double GetReferenceWidth(DependencyObject o) => (double)o.GetValue(ReferenceWidthProperty);

        private static void OnEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is TextBlock tb)
            {
                tb.SizeChanged -= OnSizeChanged;
                if ((bool)e.NewValue) tb.SizeChanged += OnSizeChanged;
            }
        }

        private static void OnSizeChanged(object sender, SizeChangedEventArgs e)
        {
            var tb = (TextBlock)sender;
            if (string.IsNullOrEmpty(tb.Text)) return;

            // Use the parent's width (the actual layout slot) rather than the TextBlock's
            // own ActualWidth: when the text is wider than its slot the TextBlock keeps its
            // natural size and overflows, so its ActualWidth does not track the available
            // space. The parent StackPanel's width is the real constraint.
            double width = tb.Parent is FrameworkElement pe && pe.ActualWidth > 0
                ? pe.ActualWidth : tb.ActualWidth;
            if (width <= 0) return;

            double max = (double)tb.GetValue(BaseFontSizeProperty);
            double reference = (double)tb.GetValue(ReferenceWidthProperty);
            if (reference <= 0) return;

            double size = max * Math.Min(1.0, width / reference);
            size = Math.Max((double)tb.GetValue(MinFontSizeProperty), size);
            size = Math.Round(size, 1);
            if (Math.Abs(size - tb.FontSize) > 0.05)
                tb.FontSize = size;
        }
    }

    /// <summary>Converts an empty string to Visible (used for the input placeholder).</summary>
    public sealed class EmptyToVisibilityConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
            => string.IsNullOrEmpty(value as string) ? Visibility.Visible : Visibility.Collapsed;

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => throw new NotSupportedException();
    }

    /// <summary>Converts a non-empty string to Visible and an empty one to Collapsed
    /// (used for transient notices below the input field).</summary>
    public sealed class EmptyToCollapsedConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
            => string.IsNullOrEmpty(value as string) ? Visibility.Collapsed : Visibility.Visible;

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => throw new NotSupportedException();
    }

    /// <summary>Inverse of BooleanToVisibilityConverter: true -> Collapsed, false -> Visible.</summary>
    public sealed class BoolToVisibilityInverseConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
            => value is bool b && b ? Visibility.Collapsed : Visibility.Visible;

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => value is Visibility v && v == Visibility.Collapsed;
    }
}
