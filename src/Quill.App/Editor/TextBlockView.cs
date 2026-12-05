using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Quill.Core.Commands;
using Quill.Core.Equations;
using Quill.Core.Model;
using Windows.Storage.Streams;
using Windows.System;
using Windows.UI.Core;

namespace Quill.App.Editor;

public interface IBlockView
{
    Block Block { get; }
    FrameworkElement Element { get; }
}

/// <summary>What block views need from the page editor.</summary>
public interface IBlockHost
{
    void BlockChanged(Block block);
    void SplitBlock(TextBlockView view, string before, string after);
    void MergeWithPrevious(TextBlockView view);
    void FocusNeighbour(IBlockView view, int direction, bool caretAtEnd);
    void ChangeType(TextBlockView view, BlockType type);
    void DeleteBlock(IBlockView view);
    void InsertBlockAfter(IBlockView view, Block block, bool focus);
    void BlockFocused(IBlockView view);
    void ShowBlockMenu(IBlockView view, FrameworkElement anchor);
    /// <summary>Runs a block-level "/" command (turn into, divider, drawing area). The "/query" text is already removed.</summary>
    void ApplySlashCommand(TextBlockView view, SlashCommand command);
    /// <summary>Moves the caret to the start of the next text block, adding a paragraph if there isn't one.</summary>
    void LeaveBlock(TextBlockView view);
}

/// <summary>
/// A paragraph, heading, list item, checklist item, quote, code or math block. Typing Markdown at the start of a
/// block changes its type ("# ", "- ", "1. ", "[] ", "> ", "```", "---", "$$"), and typing "/" opens the command menu.
/// Math blocks hold LaTeX: while editing you see the source with a live preview underneath; otherwise just the
/// rendered equation (tap it to edit).
/// </summary>
public sealed class TextBlockView : Grid, IBlockView
{
    private readonly IBlockHost _host;
    private readonly TextBox _box;
    private readonly ContentPresenter _gutter = new() { VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Right };
    private readonly Border _quoteBar;
    private readonly Button _handle;
    private readonly StackPanel _content;
    private bool _updating;

    // "/" menu
    private SlashMenu? _slash;
    private int _slashIndex = -1;
    private int _dismissedSlash = -1;

    // Math preview
    private Border? _mathPanel;
    private Image? _mathImage;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _mathTimer;
    private string? _renderedLatex;
    private ElementTheme _renderedTheme;

    public Block Block { get; }
    public FrameworkElement Element => this;
    public TextBox TextBox => _box;

    public TextBlockView(Block block, IBlockHost host)
    {
        Block = block;
        _host = host;

        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });   // drag/menu handle
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });       // indent + bullet/checkbox
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        _handle = new Button
        {
            Content = new FontIcon { Glyph = "", FontSize = 12 },
            Padding = new Thickness(2), Width = 24, Height = 24, Opacity = 0,
            VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 6, 0, 0),
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), BorderThickness = new Thickness(0),
        };
        ToolTipService.SetToolTip(_handle, "Block options");
        _handle.Click += (_, _) => _host.ShowBlockMenu(this, _handle);
        PointerEntered += (_, _) => _handle.Opacity = 0.7;
        PointerExited += (_, _) => _handle.Opacity = 0;
        Children.Add(_handle);

        Children.Add(_gutter);
        SetColumn(_gutter, 1);

        _quoteBar = new Border
        {
            Width = 3, CornerRadius = new CornerRadius(1.5), HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 4, 0, 4), Visibility = Visibility.Collapsed,
            Background = (Brush)Application.Current.Resources["ControlStrongStrokeColorDefaultBrush"],
        };
        Children.Add(_quoteBar);
        SetColumn(_quoteBar, 2);

        _box = new TextBox
        {
            Text = block.Text,
            TextWrapping = TextWrapping.Wrap,
            AcceptsReturn = true,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(4, 4, 4, 4),
            MinHeight = 0,
            IsSpellCheckEnabled = true,
        };
        _content = new StackPanel { Children = { _box } };
        Children.Add(_content);
        SetColumn(_content, 2);

        _box.TextChanged += OnTextChanged;
        _box.PreviewKeyDown += OnPreviewKeyDown;
        _box.GotFocus += (_, _) =>
        {
            _host.BlockFocused(this);
            if (Block.Type == BlockType.Math) UpdateMathLayout();
        };
        _box.LostFocus += (_, _) =>
        {
            CloseSlashMenu();
            if (Block.Type == BlockType.Math) UpdateMathLayout();
        };
        _box.SelectionChanged += (_, _) =>
        {
            if (_slash?.IsOpen == true && SlashCommands.FindTrigger(_box.Text, _box.SelectionStart) != _slashIndex) CloseSlashMenu();
        };
        ActualThemeChanged += (_, _) => { if (Block.Type == BlockType.Math) QueueMathRender(immediate: true); };
        Loaded += (_, _) => { if (Block.Type == BlockType.Math) QueueMathRender(immediate: true); };

        ApplyStyle();
    }

    public void ApplyStyle(int listNumber = 0)
    {
        var b = Block;
        double size = 15;
        var weight = FontWeights.Normal;
        double top = 0;
        switch (b.Type)
        {
            case BlockType.Heading1: size = 28; weight = FontWeights.SemiBold; top = 14; break;
            case BlockType.Heading2: size = 22; weight = FontWeights.SemiBold; top = 10; break;
            case BlockType.Heading3: size = 18; weight = FontWeights.SemiBold; top = 6; break;
        }
        _box.FontSize = size;
        _box.FontWeight = weight;
        _box.FontStyle = b.Type == BlockType.Quote ? Windows.UI.Text.FontStyle.Italic : Windows.UI.Text.FontStyle.Normal;
        _box.FontFamily = b.Type is BlockType.Code or BlockType.Math ? new FontFamily("Cascadia Mono, Consolas") : new FontFamily("Segoe UI Variable Text, Segoe UI");
        if (b.Type == BlockType.Math) _box.FontSize = 14;
        _box.Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        _box.Margin = new Thickness(b.Type == BlockType.Quote ? 12 : 0, 0, 0, 0);
        _box.PlaceholderText = b.Type switch
        {
            BlockType.Heading1 => "Heading 1",
            BlockType.Heading2 => "Heading 2",
            BlockType.Heading3 => "Heading 3",
            BlockType.Checklist => "To-do",
            BlockType.Bullet or BlockType.Numbered => "List",
            BlockType.Code => "Code",
            BlockType.Math => @"LaTeX equation, e.g. \frac{a}{b} + \sqrt{x}",
            _ => "",
        };
        _box.Opacity = b.Type == BlockType.Checklist && b.Checked ? 0.55 : 1;
        _quoteBar.Visibility = b.Type == BlockType.Quote ? Visibility.Visible : Visibility.Collapsed;
        Margin = new Thickness(0, top, 0, 0);

        var indent = b.IsList ? b.Indent * 24.0 : 0;
        _gutter.Margin = new Thickness(indent, 0, 0, 0);
        _gutter.Content = b.Type switch
        {
            BlockType.Bullet => Marker((b.Indent % 3) switch { 0 => "•", 1 => "◦", _ => "▪" }, size),
            BlockType.Numbered => Marker(listNumber + ".", size),
            BlockType.Checklist => CheckBoxFor(b),
            _ => null,
        };

        if (b.Type == BlockType.Code) EnsureCodeFooter();
        if (_codeFooter is not null) _codeFooter.Visibility = b.Type == BlockType.Code ? Visibility.Visible : Visibility.Collapsed;

        if (b.Type == BlockType.Math)
        {
            EnsureMathPreview();
            QueueMathRender(immediate: _renderedLatex is null);
        }
        UpdateMathLayout();
    }

    private static TextBlock Marker(string text, double size) => new()
    {
        Text = text, FontSize = size, MinWidth = 22, TextAlignment = TextAlignment.Right,
        Margin = new Thickness(0, 4, 4, 0), Opacity = 0.8,
    };

    private CheckBox CheckBoxFor(Block b)
    {
        var cb = new CheckBox { IsChecked = b.Checked, MinWidth = 0, Margin = new Thickness(0, 0, 0, 0), Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Top };
        cb.Checked += (_, _) => SetChecked(true);
        cb.Unchecked += (_, _) => SetChecked(false);
        return cb;
    }

    private void SetChecked(bool value)
    {
        if (Block.Checked == value) return;
        Block.Checked = value;
        _box.Opacity = value ? 0.55 : 1;
        _host.BlockChanged(Block);
    }

    public void FocusText(bool caretAtEnd = true, int? caret = null)
    {
        if (_box.Visibility != Visibility.Visible)
        {
            // A rendered math block hides its source until you edit it; it has to be laid out before it can take focus.
            _box.Visibility = Visibility.Visible;
            DispatcherQueue.TryEnqueue(() => FocusText(caretAtEnd, caret));
            return;
        }
        _box.Focus(FocusState.Programmatic);
        var pos = caret ?? (caretAtEnd ? _box.Text.Length : 0);
        _box.Select(Math.Clamp(pos, 0, _box.Text.Length), 0);
    }

    public void SetText(string text)
    {
        _updating = true;
        _box.Text = text;
        Block.Text = text;
        _updating = false;
    }

    private void OnTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_updating) return;
        var text = _box.Text.Replace("\r\n", "\n").Replace('\r', '\n');
        Block.Text = text;

        // Markdown-style shortcuts typed at the very start of a paragraph.
        if (Block.Type is BlockType.Paragraph or BlockType.Bullet or BlockType.Numbered && _box.SelectionStart <= 5)
        {
            (string Prefix, BlockType Type)[] rules =
            {
                ("### ", BlockType.Heading3), ("## ", BlockType.Heading2), ("# ", BlockType.Heading1),
                ("[] ", BlockType.Checklist), ("[ ] ", BlockType.Checklist), ("- [ ] ", BlockType.Checklist),
                ("- ", BlockType.Bullet), ("* ", BlockType.Bullet), ("1. ", BlockType.Numbered), ("> ", BlockType.Quote),
            };
            foreach (var (prefix, type) in rules)
            {
                if (!text.StartsWith(prefix, StringComparison.Ordinal)) continue;
                if (Block.Type == type) break;
                if (Block.Type != BlockType.Paragraph && !(type == BlockType.Checklist && Block.Type == BlockType.Bullet)) break;
                SetText(text[prefix.Length..]);
                _host.ChangeType(this, type);
                FocusText(false);
                return;
            }
            if (Block.Type == BlockType.Paragraph && text == "```")
            {
                SetText("");
                _host.ChangeType(this, BlockType.Code);
                return;
            }
            if (Block.Type == BlockType.Paragraph && text == "---")
            {
                SetText("");
                _host.ChangeType(this, BlockType.Divider);
                return;
            }
            if (Block.Type == BlockType.Paragraph && text == "$$")
            {
                SetText("");
                _host.ChangeType(this, BlockType.Math);
                FocusText();
                return;
            }
        }
        _host.BlockChanged(Block);
        if (Block.Type == BlockType.Math) QueueMathRender();
        else if (Block.Type != BlockType.Code) UpdateSlashMenu();
    }

    // =====================================================================================  "/" command menu

    private void UpdateSlashMenu()
    {
        var trigger = SlashCommands.FindTrigger(_box.Text, _box.SelectionStart);
        if (trigger < 0 || trigger == _dismissedSlash)
        {
            if (trigger < 0) _dismissedSlash = -1;
            CloseSlashMenu();
            return;
        }
        if (_slash is null)
        {
            _slash = new SlashMenu();
            _slash.Chosen += RunSlashCommand;
        }
        if (_slash.IsOpen && trigger != _slashIndex) _slash.Close();
        _slashIndex = trigger;
        var query = _box.Text.Substring(trigger + 1, _box.SelectionStart - trigger - 1);
        if (!_slash.Show(_box, trigger, query)) _slashIndex = -1;
    }

    private void CloseSlashMenu()
    {
        _slash?.Close();
        _slashIndex = -1;
    }

    private void RunSlashCommand(SlashCommand cmd)
    {
        // Remove "/query" from the text first.
        var text = _box.Text;
        var start = Math.Clamp(_slashIndex < 0 ? SlashCommands.FindTrigger(text, _box.SelectionStart) : _slashIndex, 0, text.Length);
        var end = Math.Clamp(_box.SelectionStart, start, text.Length);
        _slashIndex = -1;
        SetText((text[..start] + text[end..]).Replace("\r\n", "\n").Replace('\r', '\n'));
        _box.Select(Math.Min(start, _box.Text.Length), 0);
        _host.BlockChanged(Block);

        var now = DateTime.Now;
        switch (cmd.Action)
        {
            case SlashAction.InsertToday: InsertAtCaret(SlashCommands.FormatDate(now)); break;
            case SlashAction.InsertTomorrow: InsertAtCaret(SlashCommands.FormatDate(now.AddDays(1))); break;
            case SlashAction.InsertYesterday: InsertAtCaret(SlashCommands.FormatDate(now.AddDays(-1))); break;
            case SlashAction.InsertTime: InsertAtCaret(now.ToString("h:mm tt")); break;
            case SlashAction.PickDate: ShowDatePicker(); break;
            default: _host.ApplySlashCommand(this, cmd); break;
        }
    }

    /// <summary>Inserts <paramref name="value"/> at the caret (replacing any selection) and puts the caret after it.</summary>
    public void InsertAtCaret(string value)
    {
        var text = _box.Text;
        var start = Math.Clamp(_box.SelectionStart, 0, text.Length);
        var end = Math.Clamp(start + _box.SelectionLength, start, text.Length);
        SetText((text[..start] + value + text[end..]).Replace("\r\n", "\n").Replace('\r', '\n'));
        _host.BlockChanged(Block);
        FocusText(caret: start + value.Length);
    }

    private void ShowDatePicker()
    {
        var caret = _box.SelectionStart;
        var calendar = new CalendarView { SelectionMode = CalendarViewSelectionMode.Single };
        var flyout = new Flyout { Content = calendar, Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedLeft };
        var picked = false;
        calendar.SelectedDatesChanged += (_, e) =>
        {
            if (e.AddedDates.Count == 0) return;
            picked = true;
            flyout.Hide();
            _box.Select(Math.Min(caret, _box.Text.Length), 0);
            InsertAtCaret(SlashCommands.FormatDate(e.AddedDates[0].Date));
        };
        flyout.Closed += (_, _) => { if (!picked) FocusText(caret: caret); };
        Windows.Foundation.Point at;
        try
        {
            var r = _box.GetRectFromCharacterIndex(Math.Clamp(caret, 0, Math.Max(0, _box.Text.Length - 1)), caret >= _box.Text.Length);
            at = new Windows.Foundation.Point(r.Left, r.Bottom);
        }
        catch { at = new Windows.Foundation.Point(0, _box.ActualHeight); }
        flyout.ShowAt(_box, new Microsoft.UI.Xaml.Controls.Primitives.FlyoutShowOptions { Position = at });
    }

    // =====================================================================================  math preview

    private void EnsureMathPreview()
    {
        if (_mathPanel is not null) return;
        _mathImage = new Image { Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = Core.Export.PageLayout.ContentWidth - 48 };
        _mathPanel = new Border
        {
            Child = _mathImage,
            Padding = new Thickness(8, 6, 8, 6),
            MinHeight = 36,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
        };
        ToolTipService.SetToolTip(_mathPanel, "Tap to edit the equation");
        _mathPanel.Tapped += (_, e) => { FocusText(); e.Handled = true; };
        _mathPanel.PointerEntered += (_, _) => ProtectedCursor = Microsoft.UI.Input.InputSystemCursor.Create(Microsoft.UI.Input.InputSystemCursorShape.Hand);
        _mathPanel.PointerExited += (_, _) => ProtectedCursor = null;
        _content.Children.Add(_mathPanel);

        _mathTimer = DispatcherQueue.CreateTimer();
        _mathTimer.Interval = TimeSpan.FromMilliseconds(180);
        _mathTimer.IsRepeating = false;
        _mathTimer.Tick += (_, _) => _ = RenderMathAsync();
    }

    private void QueueMathRender(bool immediate = false)
    {
        if (_mathTimer is null) return;
        _mathTimer.Stop();
        if (immediate) _ = RenderMathAsync();
        else _mathTimer.Start();
    }

    private bool IsEditingMath => _box.FocusState != FocusState.Unfocused;

    /// <summary>Math blocks show the source while you edit (or while empty) and only the equation otherwise.</summary>
    private void UpdateMathLayout()
    {
        var math = Block.Type == BlockType.Math;
        if (_mathPanel is not null)
            _mathPanel.Visibility = math && _mathImage?.Source is not null && Block.Text.Trim().Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        var showSource = !math || IsEditingMath || Block.Text.Trim().Length == 0 || _mathImage?.Source is null;
        _box.Visibility = showSource ? Visibility.Visible : Visibility.Collapsed;

        // Code, and math while you edit it, sit in a padded grey card.
        var card = Block.Type == BlockType.Code || (math && showSource);
        _content.Background = card
            ? (Brush)Application.Current.Resources["SubtleFillColorSecondaryBrush"]
            : new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        _content.Padding = card ? new Thickness(12, 10, 12, 10) : new Thickness(0);
        _content.CornerRadius = new CornerRadius(card ? 8 : 0);
        _content.Margin = new Thickness(0, card ? 4 : 0, 0, card ? 4 : 0);
    }

    // =====================================================================================  code block footer

    private Grid? _codeFooter;
    private ComboBox? _language;
    private bool _settingLanguage;

    /// <summary>Language picker and copy button under a code block.</summary>
    private void EnsureCodeFooter()
    {
        if (_codeFooter is not null) { SyncLanguage(); return; }
        _language = new ComboBox { FontSize = 12, MinWidth = 130, Padding = new Thickness(8, 2, 4, 2), MinHeight = 28 };
        ToolTipService.SetToolTip(_language, "Language");
        foreach (var l in CodeLanguages.All) _language.Items.Add(new ComboBoxItem { Content = l.Name, Tag = l.Id });
        _language.SelectionChanged += (_, _) =>
        {
            if (_settingLanguage || _language.SelectedItem is not ComboBoxItem { Tag: string id }) return;
            Block.Language = id.Length == 0 ? null : id;
            _host.BlockChanged(Block);
        };

        var copyLabel = new TextBlock { Text = "Copy", FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
        var copy = new Button
        {
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 6,
                Children = { new FontIcon { Glyph = "\uE8C8", FontSize = 12 }, copyLabel },
            },
            Padding = new Thickness(10, 3, 10, 3), MinHeight = 28,
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        ToolTipService.SetToolTip(copy, "Copy code");
        copy.Click += (_, _) =>
        {
            var data = new Windows.ApplicationModel.DataTransfer.DataPackage();
            data.SetText(Block.Text);
            Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(data);
            copyLabel.Text = "Copied";
            var t = DispatcherQueue.CreateTimer();
            t.Interval = TimeSpan.FromSeconds(1.5);
            t.IsRepeating = false;
            t.Tick += (_, _) => copyLabel.Text = "Copy";
            t.Start();
        };

        _codeFooter = new Grid { Margin = new Thickness(0, 8, 0, 0) };
        _codeFooter.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _codeFooter.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _codeFooter.Children.Add(_language);
        _codeFooter.Children.Add(copy);
        Grid.SetColumn(copy, 1);
        _content.Children.Add(_codeFooter);
        SyncLanguage();
    }

    private void SyncLanguage()
    {
        if (_language is null) return;
        var id = Block.Language ?? "";
        var item = _language.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == id);
        if (item is null)
        {
            // A language from imported Markdown that isn't in the list: keep it selectable.
            item = new ComboBoxItem { Content = CodeLanguages.NameOf(id), Tag = id };
            _language.Items.Add(item);
        }
        _settingLanguage = true;
        _language.SelectedItem = item;
        _settingLanguage = false;
    }

    private async Task RenderMathAsync()
    {
        if (_mathImage is null || Block.Type != BlockType.Math) return;
        var latex = Block.Text;
        var theme = ActualTheme;
        if (latex == _renderedLatex && theme == _renderedTheme && _mathImage.Source is not null) { UpdateMathLayout(); return; }
        var color = theme == ElementTheme.Dark ? 0xFFFFFFFFu : 0xFF1B1B1Fu;
        var scale = (float)Math.Clamp((XamlRoot?.RasterizationScale ?? 1.5) * 2, 2, 6);
        MathImage? img;
        try { img = await Task.Run(() => MathRenderer.Render(latex, 17, color, scale)); }
        catch (Exception ex)
        {
            App.Log("Math render failed: " + ex);
            img = null;
        }
        if (latex != Block.Text || Block.Type != BlockType.Math) return; // stale
        _renderedLatex = latex;
        _renderedTheme = theme;
        if (img is null || img.Png.Length == 0)
        {
            _mathImage.Source = null;
            UpdateMathLayout();
            return;
        }
        var bmp = new BitmapImage();
        using (var stream = new InMemoryRandomAccessStream())
        {
            using (var writer = new DataWriter(stream))
            {
                writer.WriteBytes(img.Png);
                await writer.StoreAsync();
                writer.DetachStream();
            }
            stream.Seek(0);
            await bmp.SetSourceAsync(stream);
        }
        if (latex != Block.Text) return;
        _mathImage.Source = bmp;
        _mathImage.Width = img.Width;
        _mathImage.Height = img.Height;
        ToolTipService.SetToolTip(_mathPanel, img.Error is null ? "Tap to edit the equation" : img.Error);
        UpdateMathLayout();
    }

    private static bool IsDown(VirtualKey key) =>
        Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);

    private void OnPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        var shift = IsDown(VirtualKey.Shift);
        var ctrl = IsDown(VirtualKey.Control);
        var alt = IsDown(VirtualKey.Menu);
        var caret = _box.SelectionStart;
        var text = _box.Text;

        if (_slash?.IsOpen == true)
        {
            switch (e.Key)
            {
                case VirtualKey.Down: _slash.MoveSelection(1); e.Handled = true; return;
                case VirtualKey.Up: _slash.MoveSelection(-1); e.Handled = true; return;
                case VirtualKey.Enter:
                case VirtualKey.Tab:
                    _slash.CommitSelection(); e.Handled = true; return;
                case VirtualKey.Escape:
                    _dismissedSlash = _slashIndex;
                    CloseSlashMenu(); e.Handled = true; return;
            }
        }

        switch (e.Key)
        {
            case VirtualKey.Enter when Block.Type == BlockType.Math && !shift:
                // Enter finishes the equation; Shift+Enter adds a line.
                _host.LeaveBlock(this);
                e.Handled = true;
                break;

            case VirtualKey.Escape when Block.Type == BlockType.Math:
                _host.LeaveBlock(this);
                e.Handled = true;
                break;

            case VirtualKey.Enter when ctrl && Block.Type == BlockType.Checklist:
                SetChecked(!Block.Checked);
                ApplyStyle();
                e.Handled = true;
                break;

            case VirtualKey.Enter when !shift || Block.Type is BlockType.Heading1 or BlockType.Heading2 or BlockType.Heading3:
                if (Block.Type == BlockType.Code && !ctrl) return; // Enter = newline inside code; Ctrl+Enter leaves it.
                if (Block.IsList && text.Length == 0)
                {
                    // Enter on an empty list item ends the list.
                    if (Block.Indent > 0) { Block.Indent--; _host.ChangeType(this, Block.Type); }
                    else _host.ChangeType(this, BlockType.Paragraph);
                    e.Handled = true;
                    return;
                }
                var end = caret + _box.SelectionLength;
                _host.SplitBlock(this, text[..Math.Min(caret, text.Length)], text[Math.Min(end, text.Length)..]);
                e.Handled = true;
                break;

            case VirtualKey.Back when caret == 0 && _box.SelectionLength == 0:
                if (Block.IsList && Block.Indent > 0) { Block.Indent--; _host.ChangeType(this, Block.Type); }
                else if (Block.Type != BlockType.Paragraph) _host.ChangeType(this, BlockType.Paragraph);
                else _host.MergeWithPrevious(this);
                e.Handled = true;
                break;

            case VirtualKey.Delete when caret == text.Length && _box.SelectionLength == 0 && text.Length == 0:
                _host.DeleteBlock(this);
                e.Handled = true;
                break;

            case VirtualKey.Tab when Block.IsList:
                Block.Indent = Math.Clamp(Block.Indent + (shift ? -1 : 1), 0, 6);
                _host.ChangeType(this, Block.Type);
                e.Handled = true;
                break;

            case VirtualKey.Up when !shift && IsOnFirstLine():
                _host.FocusNeighbour(this, -1, true);
                e.Handled = true;
                break;

            case VirtualKey.Down when !shift && IsOnLastLine():
                _host.FocusNeighbour(this, 1, false);
                e.Handled = true;
                break;

            case VirtualKey.Number1 when ctrl && alt: _host.ChangeType(this, BlockType.Heading1); e.Handled = true; break;
            case VirtualKey.Number2 when ctrl && alt: _host.ChangeType(this, BlockType.Heading2); e.Handled = true; break;
            case VirtualKey.Number3 when ctrl && alt: _host.ChangeType(this, BlockType.Heading3); e.Handled = true; break;
            case VirtualKey.Number0 when ctrl && alt: _host.ChangeType(this, BlockType.Paragraph); e.Handled = true; break;
            case VirtualKey.Number8 when ctrl && shift: _host.ChangeType(this, BlockType.Bullet); e.Handled = true; break;
            case VirtualKey.Number7 when ctrl && shift: _host.ChangeType(this, BlockType.Numbered); e.Handled = true; break;
            case VirtualKey.Number9 when ctrl && shift: _host.ChangeType(this, BlockType.Checklist); e.Handled = true; break;
        }
    }

    private bool IsOnFirstLine()
    {
        if (_box.Text.Length == 0 || _box.SelectionStart == 0) return true;
        try
        {
            var first = _box.GetRectFromCharacterIndex(0, false);
            var here = _box.GetRectFromCharacterIndex(Math.Min(_box.SelectionStart, _box.Text.Length - 1), _box.SelectionStart >= _box.Text.Length);
            return here.Top <= first.Top + 2;
        }
        catch { return false; }
    }

    private bool IsOnLastLine()
    {
        var len = _box.Text.Length;
        if (len == 0 || _box.SelectionStart >= len) return true;
        try
        {
            var last = _box.GetRectFromCharacterIndex(len - 1, true);
            var here = _box.GetRectFromCharacterIndex(_box.SelectionStart, false);
            return here.Top >= last.Top - 2;
        }
        catch { return false; }
    }
}
