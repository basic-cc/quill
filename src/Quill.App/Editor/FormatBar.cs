using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Quill.App.Ink;
using Quill.Core.Model;
using Quill.Core.Text;
using Windows.System;

namespace Quill.App.Editor;

/// <summary>
/// The text formatting bar above the page: paragraph style | font size − / box / + | bold, italic, underline,
/// text colour, highlight | link, image | alignment, line spacing | checklist, bullets, numbers, outdent, indent |
/// clear formatting. It acts on the text block that last had the caret; its buttons don't take focus, so the
/// selection stays where it was.
/// </summary>
public sealed class FormatBar : UserControl
{
    private static readonly (BlockType Type, string Label, double Size, bool Bold, bool Muted)[] Styles =
    {
        (BlockType.Paragraph, "Normal text", 14, false, false),
        (BlockType.Title, "Title", 22, false, false),
        (BlockType.Subtitle, "Subtitle", 15, false, true),
        (BlockType.Heading1, "Heading 1", 19, true, false),
        (BlockType.Heading2, "Heading 2", 16, true, false),
        (BlockType.Heading3, "Heading 3", 14, true, false),
    };

    private readonly PageEditor _editor;
    private readonly ComboBox _style;
    private readonly TextBox _size;
    private readonly Button _minus, _plus, _bold, _italic, _underline, _color, _highlight, _link, _image;
    private readonly Button _align, _spacing, _check, _bullets, _numbers, _outdent, _indent, _clear;
    private readonly Icon _alignIcon;
    private readonly Border _colorBar, _highlightBar;
    private readonly Flyout _linkFlyout;
    private readonly TextBox _linkText, _linkUrl;
    private readonly StackPanel _linkTextRow;
    private readonly Button _linkRemove, _linkOpen;
    private bool _linkApplied;
    private uint _lastColor = TextPalette.Text[1].Argb;
    private uint _lastHighlight = TextPalette.Highlight[0].Light;
    private FormatState? _state;
    private bool _syncing;

    private readonly Border _band;
    private readonly StackPanel _row;
    private double _leftInset, _reserved, _above;

    public FormatBar(PageEditor editor)
    {
        _editor = editor;
        IsTabStop = false;
        Resources.ThemeDictionaries["Light"] = ButtonBrushes(0x120F172A, 0x1F0F172A, light: true);
        Resources.ThemeDictionaries["Dark"] = ButtonBrushes(0x14FFFFFF, 0x24FFFFFF, light: false);
        Resources.ThemeDictionaries["Default"] = ButtonBrushes(0x14FFFFFF, 0x24FFFFFF, light: false);

        _style = new ComboBox
        {
            Width = 136, MinWidth = 0, Height = 32, FontSize = 13, VerticalAlignment = VerticalAlignment.Center,
            BorderThickness = new Thickness(0),
            PlaceholderText = "Normal text", IsTabStop = false,
        };
        foreach (var s in Styles)
        {
            _style.Items.Add(new ComboBoxItem
            {
                Content = s.Label, Tag = s.Type, FontSize = s.Size,
                FontWeight = s.Bold ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
                Opacity = s.Muted ? 0.7 : 1,
            });
        }
        ToolTipService.SetToolTip(_style, "Paragraph style");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(_style, "ParagraphStyle");
        _style.SelectionChanged += (_, _) =>
        {
            if (_syncing || _style.SelectedItem is not ComboBoxItem { Tag: BlockType type }) return;
            WithText(t => _editor.SetParagraphStyle(t, type));
        };
        _style.DropDownClosed += (_, _) => _editor.FocusedText?.Refocus();

        _minus = Tool(IconPaths.Minus, "Decrease font size (Ctrl+Shift+,)", () => WithRich(t => t.SetFontSize(t.CurrentFontSize - 1)), 16);
        _plus = Tool(IconPaths.Plus, "Increase font size (Ctrl+Shift+.)", () => WithRich(t => t.SetFontSize(t.CurrentFontSize + 1)), 16);
        _size = new TextBox
        {
            Width = 44, MinWidth = 0, Height = 28, MinHeight = 0, FontSize = 13, Padding = new Thickness(2, 4, 2, 2),
            TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4),
            BorderBrush = InkToolbar.Res("ControlStrokeColorDefaultBrush"),
        };
        ToolTipService.SetToolTip(_size, "Font size");
        _size.KeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.Enter)
            {
                if (double.TryParse(_size.Text, out var v) && v > 0) WithRich(t => t.SetFontSize(v));
                else _editor.FocusedText?.Refocus();
                e.Handled = true;
            }
            else if (e.Key == VirtualKey.Escape)
            {
                _editor.FocusedText?.Refocus();
                e.Handled = true;
            }
        };
        _size.LostFocus += (_, _) => Show(_state);

        _bold = Tool(IconPaths.Bold, "Bold (Ctrl+B)", () => WithRich(t => t.ToggleBold()));
        _italic = Tool(IconPaths.Italic, "Italic (Ctrl+I)", () => WithRich(t => t.ToggleItalic()));
        _underline = Tool(IconPaths.Underline, "Underline (Ctrl+U)", () => WithRich(t => t.ToggleUnderline()));
        (_color, _colorBar) = ColorTool(IconPaths.TextColor, "Text colour", highlight: false);
        (_highlight, _highlightBar) = ColorTool(IconPaths.Highlighter, "Highlight colour", highlight: true);

        _link = Tool(IconPaths.Link, "Insert link (Ctrl+K)", ShowLinkEditor);
        _image = Tool(IconPaths.Picture, "Insert image", () => _editor.RequestInsertImage());

        _alignIcon = new Icon(IconPaths.AlignLeft, 18);
        _align = Dropdown(_alignIcon, "Align");
        _align.Flyout = AlignFlyout();
        _spacing = Dropdown(new Icon(IconPaths.LineSpacing, 18), "Line spacing");
        _spacing.Flyout = SpacingFlyout();

        _check = Tool(IconPaths.ListChecks, "Checklist (Ctrl+Shift+9)", () => ToggleList(BlockType.Checklist));
        _bullets = Tool(IconPaths.ListBullets, "Bulleted list (Ctrl+Shift+8)", () => ToggleList(BlockType.Bullet));
        _numbers = Tool(IconPaths.ListOrdered, "Numbered list (Ctrl+Shift+7)", () => ToggleList(BlockType.Numbered));
        _outdent = Tool(IconPaths.IndentDecrease, "Decrease indent (Ctrl+[)", () => WithText(t => t.Indent(-1)));
        _indent = Tool(IconPaths.IndentIncrease, "Increase indent (Ctrl+])", () => WithText(t => t.Indent(1)));
        _clear = Tool(IconPaths.ClearFormatting, "Clear formatting (Ctrl+\\)", () => WithRich(t => t.ClearFormatting()));

        // Link editor
        _linkText = new TextBox { PlaceholderText = "Text to show", Width = 280 };
        _linkUrl = new TextBox { PlaceholderText = "Paste or type a link", Width = 280 };
        _linkTextRow = new StackPanel { Spacing = 4, Children = { Caption("Text"), _linkText } };
        var apply = new Button { Content = "Apply", Style = (Style)Application.Current.Resources["AccentButtonStyle"] };
        apply.Click += (_, _) => ApplyLink();
        _linkRemove = new Button { Content = new Icon(IconPaths.Unlink, 16), Padding = new Thickness(8, 6, 8, 6) };
        ToolTipService.SetToolTip(_linkRemove, "Remove link");
        _linkRemove.Click += (_, _) =>
        {
            _linkApplied = true;
            _linkFlyout?.Hide();
            WithRich(t => t.SetLink(null));
        };
        _linkOpen = new Button { Content = new Icon(IconPaths.ExternalLink, 16), Padding = new Thickness(8, 6, 8, 6) };
        ToolTipService.SetToolTip(_linkOpen, "Open link");
        _linkOpen.Click += async (_, _) =>
        {
            if (Quill.Core.Text.Links.ToOpenableUri(_linkUrl.Text) is { } uri) await Launcher.LaunchUriAsync(uri);
        };
        foreach (var box in new[] { _linkText, _linkUrl })
            box.KeyDown += (_, e) => { if (e.Key == VirtualKey.Enter) { ApplyLink(); e.Handled = true; } };
        var buttons = new Grid { ColumnSpacing = 6 };
        buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        buttons.Children.Add(_linkOpen); Grid.SetColumn(_linkOpen, 1);
        buttons.Children.Add(_linkRemove); Grid.SetColumn(_linkRemove, 2);
        buttons.Children.Add(apply); Grid.SetColumn(apply, 3);
        _linkFlyout = new Flyout
        {
            Placement = FlyoutPlacementMode.Bottom,
            Content = new StackPanel { Spacing = 10, Children = { _linkTextRow, new StackPanel { Spacing = 4, Children = { Caption("Link"), _linkUrl } }, buttons } },
        };
        _linkFlyout.Opened += (_, _) =>
        {
            var box = _linkTextRow.Visibility == Visibility.Visible && _linkText.Text.Length == 0 ? _linkText : _linkUrl;
            box.Focus(FocusState.Programmatic);
            box.SelectAll();
        };
        _linkFlyout.Closed += (_, _) => { if (!_linkApplied) _editor.FocusedText?.Refocus(); };

        _row = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 2,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                _style, Separator(),
                _minus, _size, _plus, Separator(),
                _bold, _italic, _underline, _color, _highlight, Separator(),
                _link, _image, Separator(),
                _align, _spacing, Separator(),
                _check, _bullets, _numbers, _outdent, _indent, Separator(),
                _clear,
            },
        };
        Content = _band = new Border
        {
            // Grey like the title bar and sidebar in light mode, so the bar reads as part of the window and not the
            // page; see-through (Mica) in dark mode.
            Background = Palette.ChromeBackground,
            Padding = new Thickness(8, 4, 8, 4),
            BorderThickness = new Thickness(0, 0, 0, 1),
            BorderBrush = InkToolbar.Res("DividerStrokeColorDefaultBrush", "CardStrokeColorDefaultBrush"),
            Child = new ScrollViewer
            {
                Content = _row,
                HorizontalScrollMode = ScrollMode.Enabled,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
                VerticalScrollMode = ScrollMode.Disabled,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            },
        };
        _row.SizeChanged += (_, _) => ToolsWidthChanged?.Invoke();
        _band.SizeChanged += (_, _) => Place();
        ActualThemeChanged += (_, _) => { Show(_state); UpdateColorBars(); };
        OpacityTransition = new ScalarTransition { Duration = TimeSpan.FromMilliseconds(150) };
        Update(null);
    }

    /// <summary>Moves the buttons clear of whatever floats over the bar's left end.</summary>
    public void SetLeftInset(double inset)
    {
        _leftInset = inset;
        Place();
    }

    /// <summary>No band behind the buttons, only the page's own background (with the title at the top left).</summary>
    public void SetClear(bool clear)
    {
        _band.Background = clear ? new SolidColorBrush(Colors.Transparent) : Palette.ChromeBackground;
        _band.BorderThickness = new Thickness(0, 0, 0, clear ? 0 : 1);
    }

    /// <summary>How wide the buttons are together.</summary>
    public double ToolsWidth => _row.ActualWidth;
    public event Action? ToolsWidthChanged;

    /// <summary>
    /// Keeps the buttons out of the first <paramref name="width"/> after the inset, and out of the top
    /// <paramref name="above"/> of the bar (the page's title, see <see cref="CornerHeader"/>).
    /// </summary>
    public void SetReserved(double width, double above)
    {
        _reserved = width;
        _above = above;
        Place();
    }

    /// <summary>The buttons stay centred while that leaves the reserved part free, and move right only as far as they must.</summary>
    private void Place()
    {
        var spare = _band.ActualWidth - _leftInset - _row.ActualWidth; // both sides of the buttons together
        var shift = Math.Clamp(2 * _reserved - spare, 0, _reserved);
        var padding = new Thickness(8 + _leftInset + shift, 4 + _above, 8, 4);
        if (_band.Padding != padding) _band.Padding = padding;
    }

    public bool IsHiddenForPen { get; private set; }

    /// <summary>
    /// Fades the bar out while the pen is in use (and back in for typing). It keeps its space, so the page never
    /// jumps under the pen.
    /// </summary>
    public void SetHiddenForPen(bool hidden)
    {
        if (IsHiddenForPen == hidden) return;
        IsHiddenForPen = hidden;
        Opacity = hidden ? 0 : 1;
        IsHitTestVisible = !hidden;
    }

    // =====================================================================================  state

    /// <summary>Shows the formatting at the caret; null when no text block has the caret (most tools are then disabled).</summary>
    public void Update(FormatState? s)
    {
        if (s is not null && s == _state) return; // most keys change nothing here
        Show(s);
    }

    private void Show(FormatState? s)
    {
        _state = s;
        var text = s is not null;
        var rich = s?.Rich == true;
        foreach (var c in new Control[] { _minus, _size, _plus, _bold, _italic, _underline, _color, _highlight, _link, _align, _spacing, _clear })
            c.IsEnabled = rich;
        foreach (var c in new Control[] { _style, _check, _bullets, _numbers })
            c.IsEnabled = text;
        _outdent.IsEnabled = _indent.IsEnabled = s?.Type is BlockType.Bullet or BlockType.Numbered or BlockType.Checklist;

        _syncing = true;
        _style.SelectedItem = _style.Items.OfType<ComboBoxItem>().FirstOrDefault(i => s is not null && (BlockType)i.Tag == s.Type);
        _style.PlaceholderText = s?.Type switch
        {
            BlockType.Bullet => "Bulleted list",
            BlockType.Numbered => "Numbered list",
            BlockType.Checklist => "Checklist",
            BlockType.Quote => "Quote",
            BlockType.Code => "Code",
            BlockType.Math => "Equation",
            _ => "Normal text",
        };
        _syncing = false;

        if (_size.FocusState == FocusState.Unfocused)
            _size.Text = rich && s!.Size is { } size ? size.ToString("0.#") : "";

        SetActive(_bold, rich && s!.Bold);
        SetActive(_italic, rich && s!.Italic);
        SetActive(_underline, rich && s!.Underline);
        SetActive(_link, rich && s!.Link is not null);
        SetActive(_check, s?.Type == BlockType.Checklist);
        SetActive(_bullets, s?.Type == BlockType.Bullet);
        SetActive(_numbers, s?.Type == BlockType.Numbered);
        _alignIcon.SetData((s?.Align ?? TextAlign.Left) switch
        {
            TextAlign.Center => IconPaths.AlignCenter,
            TextAlign.Right => IconPaths.AlignRight,
            TextAlign.Justify => IconPaths.AlignJustify,
            _ => IconPaths.AlignLeft,
        });
    }

    private void SetActive(Button b, bool active) =>
        b.Background = active
            ? (ActualTheme == ElementTheme.Dark ? new SolidColorBrush(ColorHelper.FromArgb(0x2E, 0xFF, 0xFF, 0xFF)) : Palette.Get("AccentSubtleFillBrush"))
            : new SolidColorBrush(Colors.Transparent);

    private void WithText(Action<TextBlockView> action)
    {
        if (_editor.FocusedText is not { } t) return;
        action(t);
        t.Refocus();
    }

    private void WithRich(Action<TextBlockView> action)
    {
        if (_editor.FocusedText is { Block.IsRich: true } t)
        {
            action(t);
            t.Refocus();
        }
    }

    private void ToggleList(BlockType type) =>
        WithText(t => _editor.SetParagraphStyle(t, t.Block.Type == type ? BlockType.Paragraph : type));

    // =====================================================================================  link editor

    /// <summary>Opens the link editor for the selection, or for the link under the caret.</summary>
    public void ShowLinkEditor()
    {
        if (_editor.FocusedText is not { Block.IsRich: true } t) return;
        var s = t.GetFormatState();
        _linkApplied = false;
        _linkUrl.Text = s.Link ?? "";
        _linkText.Text = "";
        _linkTextRow.Visibility = s.Link is null && !s.HasSelection ? Visibility.Visible : Visibility.Collapsed;
        _linkRemove.Visibility = _linkOpen.Visibility = s.Link is null ? Visibility.Collapsed : Visibility.Visible;
        _linkFlyout.ShowAt(_link);
    }

    private void ApplyLink()
    {
        var url = _linkUrl.Text.Trim();
        var text = _linkText.Text;
        _linkApplied = true;
        _linkFlyout.Hide();
        if (url.Length == 0) { _editor.FocusedText?.Refocus(); return; }
        WithRich(t => t.SetLink(url, _linkTextRow.Visibility == Visibility.Visible ? text : null));
    }

    // =====================================================================================  building blocks

    private static ResourceDictionary ButtonBrushes(uint hover, uint pressed, bool light)
    {
        // Colours are collected in a plain dictionary first so a key can be overridden below. A WinUI ResourceDictionary
        // refuses to overwrite a key it already holds (COMException 0x800F0902), which crashed Quill on every launch.
        var c = new Dictionary<string, uint>();
        foreach (var prefix in new[] { "Button", "ComboBox" })
        {
            c[prefix + "Background"] = 0;
            c[prefix + "BackgroundPointerOver"] = hover;
            c[prefix + "BackgroundPressed"] = pressed;
            c[prefix + "BackgroundDisabled"] = 0;
            c[prefix + "BorderBrush"] = 0;
            c[prefix + "BorderBrushPointerOver"] = 0;
            c[prefix + "BorderBrushPressed"] = 0;
            c[prefix + "BorderBrushDisabled"] = 0;
        }
        c["ComboBoxBackgroundFocused"] = hover;
        c["ComboBoxBackgroundUnfocused"] = 0;
        c["ComboBoxBorderBrushFocused"] = 0;
        c["ComboBoxBorderBrushUnfocused"] = 0;
        if (light)
        {
            // On the grey bar: the style dropdown and the size box get a slightly deeper grey field, icons are
            // near-black (15.2:1), and disabled icons stay dark slate (5.5:1) instead of fading into the bar.
            c["ComboBoxBackground"] = c["ComboBoxBackgroundUnfocused"] = Palette.Field;
            c["ComboBoxBackgroundPointerOver"] = c["ComboBoxBackgroundFocused"] = Palette.FieldHover;
            c["ComboBoxBackgroundPressed"] = Palette.FieldPressed;
            c["ComboBoxBackgroundDisabled"] = Palette.FieldDisabled;
            c["ComboBoxForegroundDisabled"] = c["ComboBoxDropDownGlyphForegroundDisabled"] = Palette.InkResting;
            c["ComboBoxPlaceHolderForeground"] = Palette.Ink;
            c["TextControlBackground"] = c["TextControlBackgroundFocused"] = Palette.Field;
            c["TextControlBackgroundPointerOver"] = Palette.FieldHover;
            c["TextControlBackgroundDisabled"] = Palette.FieldDisabled;
            c["ButtonForeground"] = c["ButtonForegroundPointerOver"] = c["ButtonForegroundPressed"] = Palette.Ink;
            // Most tools are disabled until the caret is in text; they stay dark slate so the bar never looks empty.
            c["ButtonForegroundDisabled"] = Palette.InkResting;
        }

        // One fresh brush per key, each key set exactly once. Not ResourceDictionary.Add: its ContainsKey check also
        // reports keys as present on a fresh dictionary (likely the built-in theme resources) and throws on launch.
        var d = new ResourceDictionary();
        foreach (var (key, argb) in c)
            d[key] = new SolidColorBrush(ColorHelper.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb));
        return d;
    }

    private static Button Tool(string path, string tip, Action click, double iconSize = 18)
    {
        var b = new Button
        {
            Content = new Icon(path, iconSize),
            Width = 32, Height = 32, Padding = new Thickness(0), CornerRadius = new CornerRadius(6),
            AllowFocusOnInteraction = false, IsTabStop = false, VerticalAlignment = VerticalAlignment.Center,
        };
        ToolTipService.SetToolTip(b, tip);
        b.Click += (_, _) => click();
        return b;
    }

    private static Button Dropdown(Icon icon, string tip)
    {
        var b = new Button
        {
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 1, VerticalAlignment = VerticalAlignment.Center,
                Children = { icon, new Icon(IconPaths.ChevronDown, 12) { VerticalAlignment = VerticalAlignment.Center, Opacity = 0.7 } },
            },
            Height = 32, Padding = new Thickness(6, 0, 4, 0), CornerRadius = new CornerRadius(6),
            AllowFocusOnInteraction = false, IsTabStop = false, VerticalAlignment = VerticalAlignment.Center,
        };
        ToolTipService.SetToolTip(b, tip);
        return b;
    }

    private static Border Separator() => new()
    {
        Width = 1, Height = 20, Margin = new Thickness(6, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center,
        Background = InkToolbar.Res("DividerStrokeColorDefaultBrush", "CardStrokeColorDefaultBrush"),
    };

    private static TextBlock Caption(string text) => new()
    {
        Text = text, Foreground = Palette.TextSecondary, Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
    };

    private static SolidColorBrush Brush(uint argb) =>
        new(ColorHelper.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb));

    /// <summary>A colour button: the icon over a bar showing the last colour used; tapping it opens the palette.</summary>
    private (Button, Border) ColorTool(string path, string tip, bool highlight)
    {
        var bar = new Border { Width = 16, Height = 3, CornerRadius = new CornerRadius(1.5), Margin = new Thickness(0, 1, 0, 0) };
        var b = new Button
        {
            Content = new StackPanel { Spacing = 0, Children = { new Icon(path, 16), bar } },
            Width = 32, Height = 32, Padding = new Thickness(0, 2, 0, 0), CornerRadius = new CornerRadius(6),
            AllowFocusOnInteraction = false, IsTabStop = false, VerticalAlignment = VerticalAlignment.Center,
        };
        ToolTipService.SetToolTip(b, tip);
        var flyout = new Flyout { Placement = FlyoutPlacementMode.Bottom };
        flyout.Opening += (_, _) => flyout.Content = ColorGrid(flyout, highlight);
        b.Flyout = flyout;
        b.Loaded += (_, _) => UpdateColorBars();
        return (b, bar);
    }

    private void UpdateColorBars()
    {
        var dark = ActualTheme == ElementTheme.Dark;
        _colorBar.Background = Brush(_lastColor);
        _highlightBar.Background = Brush(TextPalette.HighlightFor(_lastHighlight, dark));
    }

    private FrameworkElement ColorGrid(Flyout flyout, bool highlight)
    {
        var dark = ActualTheme == ElementTheme.Dark;
        void Pick(uint? argb)
        {
            flyout.Hide();
            if (argb is { } c)
            {
                if (highlight) _lastHighlight = c;
                else _lastColor = c;
                UpdateColorBars();
            }
            WithRich(t => { if (highlight) t.SetHighlight(argb); else t.SetTextColor(argb); });
        }

        var reset = new Button
        {
            Content = highlight ? "None" : "Default",
            HorizontalAlignment = HorizontalAlignment.Stretch, AllowFocusOnInteraction = false,
        };
        reset.Click += (_, _) => Pick(null);
        var swatches = new VariableSizedWrapGrid { Orientation = Orientation.Horizontal, MaximumRowsOrColumns = 5, ItemWidth = 34, ItemHeight = 34 };
        var colors = highlight
            ? TextPalette.Highlight.Select(h => (h.Name, Stored: h.Light, Shown: dark ? h.Dark : h.Light))
            : TextPalette.Text.Select(t => (t.Name, Stored: t.Argb, Shown: t.Argb));
        foreach (var (name, stored, shown) in colors)
        {
            var swatch = new Button
            {
                Width = 26, Height = 26, Padding = new Thickness(0), CornerRadius = new CornerRadius(13),
                Background = Brush(shown), BorderBrush = InkToolbar.Res("ControlStrokeColorDefaultBrush"), BorderThickness = new Thickness(1),
                AllowFocusOnInteraction = false,
            };
            // The bar's lightweight button brushes would hide the swatch colour on hover.
            swatch.Resources["ButtonBackgroundPointerOver"] = Brush(shown);
            swatch.Resources["ButtonBackgroundPressed"] = Brush(shown);
            ToolTipService.SetToolTip(swatch, name);
            swatch.Click += (_, _) => Pick(stored);
            swatches.Children.Add(swatch);
        }
        return new StackPanel { Spacing = 8, Width = 170, Children = { reset, swatches } };
    }

    private Flyout AlignFlyout()
    {
        var flyout = new Flyout { Placement = FlyoutPlacementMode.Bottom };
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
        foreach (var (align, path, tip) in new[]
        {
            (TextAlign.Left, IconPaths.AlignLeft, "Left align (Ctrl+Shift+L)"),
            (TextAlign.Center, IconPaths.AlignCenter, "Center align (Ctrl+Shift+E)"),
            (TextAlign.Right, IconPaths.AlignRight, "Right align (Ctrl+Shift+R)"),
            (TextAlign.Justify, IconPaths.AlignJustify, "Justify (Ctrl+Shift+J)"),
        })
        {
            var b = Tool(path, tip, () =>
            {
                flyout.Hide();
                WithRich(t => t.SetAlign(align));
            });
            row.Children.Add(b);
        }
        flyout.Opening += (_, _) =>
        {
            var current = _state?.Align ?? TextAlign.Left;
            for (int i = 0; i < row.Children.Count; i++) SetActive((Button)row.Children[i], (int)current == i);
        };
        flyout.Content = row;
        return flyout;
    }

    private MenuFlyout SpacingFlyout()
    {
        var menu = new MenuFlyout { Placement = FlyoutPlacementMode.Bottom };
        foreach (var (value, label) in new[] { (1.0, "Single"), (1.15, "1.15"), (1.5, "1.5"), (2.0, "Double") })
        {
            var item = new ToggleMenuFlyoutItem { Text = label, Tag = value };
            item.Click += (_, _) => WithRich(t => t.SetLineSpacing(value));
            menu.Items.Add(item);
        }
        menu.Opening += (_, _) =>
        {
            var current = _state?.LineSpacing ?? 1;
            foreach (var item in menu.Items.OfType<ToggleMenuFlyoutItem>())
                item.IsChecked = Math.Abs((double)item.Tag - current) < 0.01;
        };
        return menu;
    }
}
