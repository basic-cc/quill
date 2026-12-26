using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Quill.App.Ink;
using Quill.Core.Export;
using Quill.Core.Ink;
using Quill.Core.Model;

namespace Quill.App.Editor;

/// <summary>
/// A drawing area between text blocks. Strokes are in block coordinates (x: 0..800 DIPs, y: 0..Height).
/// Optionally shows a background image (an imported PDF page) under the ink. Grows automatically as you write.
/// </summary>
public sealed class InkBlockView : Grid, IBlockView
{
    private readonly IBlockHost _host;
    private CanvasControl _canvas;
    private bool _canvasReleased;
    private readonly Border _frame;
    /// <summary>The frame's parts, one per sheet of paper, while the area runs over several (see <see cref="SetPageCuts"/>).</summary>
    private readonly Grid _pieces = new() { IsHitTestVisible = false };
    private IReadOnlyList<(double Y, double Gap)> _pageCuts = [];
    private double _shownGaps, _shownFlow;
    private readonly Button _expandButton;
    private readonly Border _expandPlate;
    private readonly StackPanel _footer;
    private readonly Button _clearButton;
    private readonly Button _trimButton;
    private readonly Button _selectAllButton;
    private readonly Button _moreButton;
    private readonly Button _deleteButton;
    private readonly Border _deletePill;
    private readonly TextBlock _deleteLabel;
    private DispatcherQueueTimer? _deleteTimer;
    private bool _deleteArmed;
    private readonly MenuFlyout _moreMenu;
    private readonly Button _combineButton;
    private readonly Image? _background;

    public Block Block { get; }
    public FrameworkElement Element => this;
    public BlockHandle Handle { get; }

    /// <summary>Strokes currently selected by the lasso (drawn highlighted).</summary>
    public HashSet<Stroke> Selected { get; } = new();

    /// <summary>"Clear all writing" in the footer.</summary>
    public event Action<InkBlockView>? ClearRequested;

    /// <summary>"Trim the empty space above and below the writing" in the footer.</summary>
    public event Action<InkBlockView>? TrimRequested;

    /// <summary>Select all the ink in this drawing area.</summary>
    public event Action<InkBlockView>? SelectAllRequested;

    /// <summary>The + at the bottom edge: add room below the writing.</summary>
    public event Action<InkBlockView>? ExpandRequested;

    /// <summary>How much room one tap on the + adds.</summary>
    public const double ExpandStep = 240;

    /// <summary>The X in the footer: delete this drawing area.</summary>
    public event Action<InkBlockView>? DeleteRequested;

    /// <summary>The "Combine" bar above this drawing area: merge it into the drawing area just above.</summary>
    public event Action<InkBlockView>? CombineRequested;

    /// <summary>Export the PDF page behind this area with the writing on it, or (true) choose from the pages imported with it.</summary>
    public event Action<InkBlockView, bool>? ExportPdfRequested;

    /// <summary>Export the drawing as an image ("png" or "jpg").</summary>
    public event Action<InkBlockView, string>? ExportRequested;

    /// <summary>The + on a PDF page: add a blank page below it.</summary>
    public event Action<InkBlockView>? AddPageRequested;

    /// <summary>Resize on a PDF page: show the corner button to drag.</summary>
    public event Action<InkBlockView>? ResizeRequested;

    /// <summary>The new size was accepted, for every page of the PDF (true) or only this one; or dropped (null).</summary>
    public event Action<InkBlockView, bool?>? ResizeEnded;

    /// <summary>
    /// Ink on a light background (an imported PDF page) keeps its real colour in dark mode. Ink beside or below the
    /// page is on the dark card, so it adapts. Takes the point where the ink starts, in block coordinates.
    /// </summary>
    public bool AdaptsInkAt(float x, float y) => _background is null || !PdfPageSize.Contains(Block, x, y);

    /// <summary>The corner button to drag while this PDF page is being resized, otherwise null.</summary>
    public PageSizeHandle? SizeHandle { get; private set; }

    private readonly Button? _resizeButton;
    private Border? _sizeFrame;
    private StackPanel? _sizeButtons;
    private readonly List<(Button Button, Action Press)> _sizeActions = new();

    public InkBlockView(Block block, IBlockHost host)
    {
        Block = block;
        _host = host;
        Width = PageLayout.ContentWidth;
        HorizontalAlignment = HorizontalAlignment.Left;
        Margin = new Thickness(0, 4, 0, 4);

        _frame = new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            BorderBrush = Palette.Get("CardStrokeColorDefaultBrush"),
            Background = Palette.Get("CardBackgroundFillColorSecondaryBrush"),
            IsHitTestVisible = false,
        };
        Children.Add(_frame);
        Children.Add(_pieces);

        if (block.ImagePath is not null)
        {
            var path = App.Library.ResolveAttachment(block.ImagePath);
            if (File.Exists(path))
            {
                _background = new Image
                {
                    Source = new BitmapImage(new Uri(path)),
                    Stretch = Stretch.Uniform,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Top,
                    Width = PdfPageSize.Width(block),
                    IsHitTestVisible = false,
                };
                Children.Add(_background);
            }
        }

        _canvas = NewCanvas();
        Children.Add(_canvas);

        // A round + at the bottom edge, shown while the pointer or pen is over the area: tap it for more room. On a PDF
        // page it's a labelled button that adds a blank page below instead.
        _expandButton = new Button
        {
            Content = OnPaper
                ? new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 6,
                    Children = { new Icon(IconPaths.Plus, 14), new TextBlock { Text = "Add page below", FontSize = 12, VerticalAlignment = VerticalAlignment.Center } },
                }
                : new Icon(IconPaths.Plus, 16),
            Width = OnPaper ? double.NaN : 32, Height = 32, Padding = OnPaper ? new Thickness(12, 0, 14, 0) : new Thickness(0), CornerRadius = new CornerRadius(16),
            BorderThickness = new Thickness(1), BorderBrush = Palette.Get(OnPaper ? "PaperPillStroke" : "CardStrokeColorDefaultBrush"),
            Background = Palette.Get("FooterButtonFill"),
        };
        // The button fills are see-through in dark mode, with white icons. That's lost on a white PDF page, so there the
        // buttons get a solid plate behind them (this one, and the pill around the footer).
        _expandPlate = new Border
        {
            Child = _expandButton,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, 8), CornerRadius = new CornerRadius(16),
            Background = OnPaper ? Palette.Get("PaperPillFill") : null,
            Opacity = 0,
        };
        ToolTipService.SetToolTip(_expandButton, OnPaper ? "Add a blank page below, the same size as this one" : "Make the drawing area bigger");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(_expandButton, OnPaper ? "Add page below" : "Make the drawing area bigger");
        _expandButton.Click += (_, _) => PressPlus();
        Children.Add(_expandPlate);

        // Icons only; the names show as tooltips on hover.
        _selectAllButton = FooterButton(IconPaths.SquareMousePointer, null, "Select all ink in this drawing area", () => SelectAllRequested?.Invoke(this));
        _clearButton = FooterButton(IconPaths.Eraser, null, "Clear: remove all writing in this drawing area", () => ClearRequested?.Invoke(this));
        _trimButton = FooterButton(IconPaths.Trim, null, "Trim: remove the empty space above and below the writing", () => TrimRequested?.Invoke(this));
        _moreMenu = new MenuFlyout();
        void MoreItem(string text, Action click)
        {
            var item = new MenuFlyoutItem { Text = text };
            item.Click += (_, _) => click();
            _moreMenu.Items.Add(item);
        }
        if (OnPaper)
        {
            MoreItem("Export this page as PDF…", () => ExportPdfRequested?.Invoke(this, false));
            MoreItem("Export PDF pages…", () => ExportPdfRequested?.Invoke(this, true));
        }
        else
        {
            MoreItem("Export drawing as PNG…", () => ExportRequested?.Invoke(this, "png"));
            MoreItem("Export drawing as JPEG…", () => ExportRequested?.Invoke(this, "jpg"));
        }
        _moreButton = FooterButton(IconPaths.More, null, "More", ShowMoreMenu);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(_moreButton, "InkMore"); // for the UI stress tests
        (_deleteButton, _deletePill, _deleteLabel) = DeleteButton();
        ToolTipService.SetToolTip(_moreButton, OnPaper ? "More: export as PDF" : "More: export as an image");
        _footer = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 4,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
            // Calm at rest in light mode but still readable (icons about 7:1), full strength on hover and in dark mode.
            Margin = new Thickness(0, 0, 8, 10), Opacity = 0.8,
            Children = { _selectAllButton, _clearButton },
        };
        if (OnPaper)
        {
            // Resize takes Trim's place.
            _resizeButton = FooterButton(IconPaths.Scaling, null, "Resize: make the PDF page smaller or bigger", () => ResizeRequested?.Invoke(this));
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(_resizeButton, "Resize");
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(_resizeButton, "PageResize"); // for the UI stress tests
            _footer.Children.Add(_resizeButton);
        }
        else _footer.Children.Add(_trimButton);
        _footer.Children.Add(_moreButton);
        _footer.Children.Add(_deleteButton);
        if (OnPaper)
        {
            _footer.Background = Palette.Get("PaperPillFill");
            _footer.BorderBrush = Palette.Get("PaperPillStroke");
            _footer.BorderThickness = new Thickness(1);
            _footer.CornerRadius = new CornerRadius(12);
            _footer.Padding = new Thickness(4);
        }
        _footer.PointerEntered += (_, _) => _footer.Opacity = 1;
        _footer.PointerExited += (_, _) => { if (!_deleteArmed) _footer.Opacity = FooterRestOpacity; };
        _footer.ActualThemeChanged += (_, _) => _footer.Opacity = FooterRestOpacity;
        _footer.Loaded += (_, _) => _footer.Opacity = FooterRestOpacity;
        _footer.Resources.ThemeDictionaries["Light"] = Palette.LightToolbarButtons();
        // Dark mode gets explicit values too (white icons), rather than whatever the inherited button theme supplies.
        _footer.Resources.ThemeDictionaries["Default"] = Palette.DarkToolbarButtons();
        Children.Add(_footer);

        // Shown (by the editor) when the block above is also a drawing area.
        _combineButton = new Button
        {
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 6,
                Children = { new Icon(IconPaths.ArrowUpToLine, 14), new TextBlock { Text = "Combine with the drawing above", FontSize = 12, VerticalAlignment = VerticalAlignment.Center } },
            },
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, -CombineGap + 2, 0, 0), Height = CombineGap - 4,
            Padding = new Thickness(12, 0, 12, 0), CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(0),
            Background = Palette.Get("SubtleFillColorSecondaryBrush"),
            Visibility = Visibility.Collapsed, Opacity = 0.75,
        };
        _combineButton.Click += (_, _) => CombineRequested?.Invoke(this);
        Children.Add(_combineButton);

        // The grip sits just outside the area's left edge, so it never covers writing. Like the footer it stays
        // (dimmed) at rest: a finger has no hover to reveal it, and the area has no caret to show it either.
        Handle = new BlockHandle(this, host) { AlwaysVisible = true, Margin = new Thickness(-28, 4, 0, 0) };
        Children.Add(Handle);
        PointerEntered += (_, _) => Handle.SetPointerOver(true);
        PointerExited += (_, _) => Handle.SetPointerOver(false);

        ContextRequested += (_, e) =>
        {
            _host.ShowBlockMenu(this, this);
            e.Handled = true;
        };

        // Moving the area up or down the page (its grip, or Move up/down) takes it out of the page and puts it back,
        // which raises Unloaded and then Loaded. Win2D's RemoveFromVisualTree also drops the canvas's Draw handlers,
        // so a canvas released on that Unloaded never drew again: the writing vanished after a drag. Release it only
        // when the area has really left (WinUI can raise Unloaded after the new Loaded), and give an area that comes
        // back a fresh canvas.
        Unloaded += (_, _) =>
        {
            if (IsLoaded) return; // already back in the page
            StopLayoutAnimation();
            DisarmDelete();
            if (_canvasReleased) return;
            _canvasReleased = true;
            _canvas.RemoveFromVisualTree();
        };
        Loaded += (_, _) =>
        {
            if (!_canvasReleased) return;
            _canvasReleased = false;
            var dpi = _canvas.DpiScale;
            var i = Math.Max(0, Children.IndexOf(_canvas)); // keep it above the frame and background, below the buttons
            Children.Remove(_canvas);
            _canvas = NewCanvas();
            try { _canvas.DpiScale = dpi; }
            catch (Exception ex) { App.Log("DpiScale failed: " + ex.Message); }
            Children.Insert(i, _canvas);
        };
        ApplyPageSize();
    }

    private CanvasControl NewCanvas()
    {
        var c = new CanvasControl { IsHitTestVisible = false };
        c.Draw += OnDraw;
        return c;
    }

    /// <summary>Renders the ink at <paramref name="scale"/> times the normal resolution (used while zoomed in).</summary>
    public void SetResolutionScale(float scale)
    {
        // Keep the backing surface within GPU texture limits.
        var raster = XamlRoot?.RasterizationScale ?? 1.0;
        var largest = Math.Max(PageLayout.ContentWidth, Math.Max(1, ActualHeight)) * raster;
        var cap = (float)Math.Max(1, 8192 / largest);
        var target = Math.Clamp(scale, 0.25f, Math.Min(4f, cap));
        if (Math.Abs(_canvas.DpiScale - target) < 0.01f) return;
        try { _canvas.DpiScale = target; }
        catch (Exception ex) { App.Log("DpiScale failed: " + ex.Message); }
    }

    private const double CombineGap = 28;
    // Dimmed at rest in light mode only; in dark mode the icons stay at full strength so they read clearly on the dark card.
    private double FooterRestOpacity => OnPaper || _footer.ActualTheme == ElementTheme.Dark ? 1.0 : 0.8;

    /// <summary>There's a PDF page behind this area.</summary>
    private bool OnPaper => _background is not null;

    /// <summary>Shows the "Combine" bar in a gap above this drawing area.</summary>
    public void ShowCombineBar(bool show)
    {
        _combineButton.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        Margin = new Thickness(0, show ? CombineGap : 4, 0, 4);
    }

    private void ShowMoreMenu() => _moreMenu.ShowAt(_moreButton);

    // ---- the X asks first: one press turns it into a red "Delete?" pill, a second press within a few seconds deletes.
    private const uint DeleteRed = 0xFFC42B1C;   // Fluent critical red; white text on it is 5.6:1

    private (Button, Border, TextBlock) DeleteButton()
    {
        var label = new TextBlock
        {
            Text = "Delete?", FontSize = 12, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = Palette.Solid(0xFFFFFFFF), VerticalAlignment = VerticalAlignment.Center,
            Visibility = Visibility.Collapsed,
        };
        var icon = new Icon(IconPaths.Close, 14);
        // The pill draws its own padding and red fill, so the button's hover fill sits behind it.
        var pill = new Border
        {
            Padding = new Thickness(8, 3, 8, 3), CornerRadius = new CornerRadius(8),
            Background = Palette.Solid(0x00000000),
            Child = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, Children = { icon, label } },
        };
        var b = new Button
        {
            Content = pill,
            Padding = new Thickness(0), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(0),
            Background = Palette.Get("FooterButtonFill"),
        };
        ToolTipService.SetToolTip(b, "Delete this drawing area");
        b.Click += (_, _) => PressDelete();
        return (b, pill, label);
    }

    private void PressDelete()
    {
        if (_deleteArmed)
        {
            DisarmDelete();
            DeleteRequested?.Invoke(this);
            return;
        }
        _deleteArmed = true;
        _deletePill.Background = Palette.Solid(DeleteRed);
        _deleteLabel.Visibility = Visibility.Visible;
        if (_deletePill.Child is StackPanel sp && sp.Children[0] is Icon icon) icon.Tint = Palette.Solid(0xFFFFFFFF);
        ToolTipService.SetToolTip(_deleteButton, "Press again to delete this drawing area");
        _footer.Opacity = 1;
        StopDeleteTimer();
        if (DispatcherQueue?.CreateTimer() is not { } timer) return;
        _deleteTimer = timer;
        timer.Interval = TimeSpan.FromSeconds(3);
        timer.IsRepeating = false;
        timer.Tick += OnDeleteTimer;
        timer.Start();
    }

    private void OnDeleteTimer(DispatcherQueueTimer sender, object e) => DisarmDelete();

    /// <summary>Lets go of the timer too: the drawing area and a timer holding each other would stay in memory for good.</summary>
    private void StopDeleteTimer()
    {
        if (_deleteTimer is null) return;
        _deleteTimer.Stop();
        _deleteTimer.Tick -= OnDeleteTimer;
        _deleteTimer = null;
    }

    private void DisarmDelete()
    {
        if (!_deleteArmed) return;
        _deleteArmed = false;
        StopDeleteTimer();
        _deletePill.Background = Palette.Solid(0x00000000);
        _deleteLabel.Visibility = Visibility.Collapsed;
        if (_deletePill.Child is StackPanel sp && sp.Children[0] is Icon icon) icon.Tint = null;
        ToolTipService.SetToolTip(_deleteButton, "Delete this drawing area");
        _footer.Opacity = FooterRestOpacity;
    }

    // ---- resizing a PDF page: a corner button to drag, and buttons beside it to accept the size.

    /// <summary>Shows the corner button, an outline around the page, and the Apply buttons.</summary>
    /// <param name="severalPages">The PDF has more pages in this note, so the size can go to all of them.</param>
    public void BeginResizeMode(bool severalPages)
    {
        if (!OnPaper || SizeHandle is not null) return;
        DisarmDelete();
        _sizeFrame = new Border
        {
            BorderBrush = Palette.Solid(0xFF005FB8), BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(2),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false,
        };
        _sizeButtons = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 4, Padding = new Thickness(4), CornerRadius = new CornerRadius(12),
            Background = Palette.Get("PaperPillFill"), BorderBrush = Palette.Get("PaperPillStroke"), BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
        };
        _sizeButtons.Resources.ThemeDictionaries["Light"] = Palette.LightToolbarButtons();
        _sizeButtons.Resources.ThemeDictionaries["Default"] = Palette.DarkToolbarButtons();
        void Add(string? icon, string? text, string tip, bool? pages)
        {
            void Press() => ResizeEnded?.Invoke(this, pages);
            var b = FooterButton(icon, text, tip, Press);
            _sizeActions.Add((b, Press));
            _sizeButtons.Children.Add(b);
        }
        Add(null, "Apply to this page only", "Keep this size on this page", false);
        if (severalPages) Add(null, "Apply to all pages", "Give every page of this PDF this size", true);
        Add(IconPaths.Close, null, "Cancel: go back to the size it was (Esc)", null);
        SizeHandle = new PageSizeHandle(_host) { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
        Children.Add(_sizeFrame);
        Children.Add(_sizeButtons);
        Children.Add(SizeHandle);
        _footer.Visibility = _expandPlate.Visibility = Visibility.Collapsed;
        ApplyPageSize();
    }

    public void EndResizeMode()
    {
        if (SizeHandle is null) return;
        foreach (var el in new UIElement?[] { _sizeFrame, _sizeButtons, SizeHandle }) if (el is not null) Children.Remove(el);
        _sizeFrame = null;
        _sizeButtons = null;
        _sizeActions.Clear();
        SizeHandle = null;
        _footer.Visibility = _expandPlate.Visibility = Visibility.Visible;
    }

    /// <summary>Lays the page and its buttons out at the size the block says, after that changed.</summary>
    public void ApplyPageSize()
    {
        if (_background is not null)
        {
            double width = PdfPageSize.Width(Block), edge = PdfPageSize.Left(Block), height = PdfPageSize.Height(Block);
            _background.Width = width;
            // The card is only as wide as the page, so nothing shows beside a smaller one.
            _frame.HorizontalAlignment = HorizontalAlignment.Center;
            _frame.Width = width;
            Handle.Margin = new Thickness(edge - 28, 4, 0, 0);
            _footer.Margin = new Thickness(0, 0, edge + 8, 10);
            // On a narrow page the + would sit under the footer's buttons, so it goes above them.
            _expandPlate.Margin = new Thickness(0, 0, 0, width < 560 ? 54 : 8);
            if (SizeHandle is not null && _sizeFrame is not null && _sizeButtons is not null)
            {
                _sizeFrame.Width = width;
                _sizeFrame.Height = height;
                SizeHandle.Margin = new Thickness(0, Math.Max(0, height - PageSizeHandle.Size - 6), edge + 6, 0);
                _sizeButtons.Margin = new Thickness(0, Math.Max(0, height - PageSizeHandle.Size - 4), edge + PageSizeHandle.Size + 14, 0);
            }
        }
        ApplyHeight();
    }

    /// <summary>The + at the bottom: a page below on a PDF, more room otherwise.</summary>
    private void PressPlus()
    {
        if (OnPaper) AddPageRequested?.Invoke(this);
        else ExpandRequested?.Invoke(this);
    }

    private static Button FooterButton(string? icon, string? text, string tip, Action click)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
        if (icon is not null) content.Children.Add(new Icon(icon, 14));
        if (text is not null) content.Children.Add(new TextBlock { Text = text, FontSize = 12, VerticalAlignment = VerticalAlignment.Center });
        var b = new Button
        {
            Content = content,
            Padding = new Thickness(8, 3, 8, 3), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(0),
            Background = Palette.Get("FooterButtonFill"),
        };
        ToolTipService.SetToolTip(b, tip);
        if (text is not null) Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(b, text);
        b.Click += (_, _) => click();
        return b;
    }

    private bool Hit(FrameworkElement el, Windows.Foundation.Point p)
    {
        if (el.Visibility != Visibility.Visible || el.ActualWidth <= 0) return false;
        var r = el.TransformToVisual(this).TransformBounds(new Windows.Foundation.Rect(0, 0, el.ActualWidth, el.ActualHeight));
        return r.Contains(p);
    }

    /// <summary>
    /// The pen goes to the page's input layer, not to these buttons, so the editor asks here first.
    /// Returns the footer action under <paramref name="p"/> (block coordinates), if any.
    /// </summary>
    public Action? FooterActionAt(Windows.Foundation.Point p)
    {
        if (SizeHandle is not null) // being resized: only these buttons show
        {
            foreach (var (button, press) in _sizeActions) if (Hit(button, p)) return press;
            return null;
        }
        if (Hit(_clearButton, p)) return () => ClearRequested?.Invoke(this);
        if (_resizeButton is not null && Hit(_resizeButton, p)) return () => ResizeRequested?.Invoke(this);
        if (!OnPaper && Hit(_trimButton, p)) return () => TrimRequested?.Invoke(this);
        if (Hit(_selectAllButton, p)) return () => SelectAllRequested?.Invoke(this);
        if (Hit(_moreButton, p)) return ShowMoreMenu;
        if (Hit(_deleteButton, p)) return PressDelete;
        if (Hit(_combineButton, p)) return () => CombineRequested?.Invoke(this);
        if (_expandPlate.Visibility == Visibility.Visible && Hit(_expandButton, p)) return PressPlus;
        if (OnPaper && Hit(_footer, p)) return () => { }; // between the buttons: ink there would be hidden by the pill
        return null;
    }

    /// <summary>Shows the + while the pointer or pen is over this area (the editor reports pen hover).</summary>
    public void SetHovered(bool hovered) => _expandPlate.Opacity = hovered ? 1 : 0;

    private double BackgroundHeight => PdfPageSize.Height(Block);

    public void SetHeight(double h)
    {
        Block.Height = Math.Max(80, h);
        ApplyHeight();
    }

    private void ApplyHeight()
    {
        StopLayoutAnimation();
        ShowHeight(Math.Max(Block.Height, BackgroundHeight));
        _canvas.Invalidate();
    }

    /// <summary>The area's height without the gaps between sheets of paper that it runs across.</summary>
    public double FlowHeight => _pageCuts.Count > 0 && ActualHeight > 0 ? _shownFlow : ActualHeight;

    /// <summary>
    /// Page view: where the area is cut by the end of a sheet (block coordinates), and how far below that the next
    /// sheet starts. Only the drawing on screen comes apart: strokes keep their coordinates.
    /// </summary>
    public void SetPageCuts(IReadOnlyList<(double Y, double Gap)> cuts)
    {
        if (cuts.Count == _pageCuts.Count && cuts.Zip(_pageCuts).All(c => Math.Abs(c.First.Y - c.Second.Y) < 0.25 && Math.Abs(c.First.Gap - c.Second.Gap) < 0.25)) return;
        _pageCuts = cuts;
        ApplyHeight();
    }

    /// <summary>Makes the area this tall, plus the gaps between sheets that fall inside it.</summary>
    private void ShowHeight(double flow)
    {
        var cuts = _pageCuts.Where(c => c.Y < flow - 0.5).ToList();
        _shownGaps = cuts.Sum(c => c.Gap);
        _shownFlow = flow;
        Height = flow + _shownGaps;
        // The frame would run across the desk between the sheets: a part on each sheet instead.
        _frame.Visibility = cuts.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
        while (_pieces.Children.Count > (cuts.Count > 0 ? cuts.Count + 1 : 0)) _pieces.Children.RemoveAt(_pieces.Children.Count - 1);
        if (cuts.Count == 0) return;
        double from = 0, shift = 0;
        for (var i = 0; i <= cuts.Count; i++)
        {
            var to = i < cuts.Count ? cuts[i].Y : flow;
            if (_pieces.Children.Count <= i)
                _pieces.Children.Add(new Border
                {
                    BorderThickness = _frame.BorderThickness, CornerRadius = _frame.CornerRadius, BorderBrush = _frame.BorderBrush,
                    Background = _frame.Background, VerticalAlignment = VerticalAlignment.Top,
                });
            var piece = (Border)_pieces.Children[i];
            piece.HorizontalAlignment = _frame.HorizontalAlignment;
            piece.Width = _frame.Width;
            piece.Height = Math.Max(0, to - from);
            piece.Margin = new Thickness(0, from + shift, 0, 0);
            if (i < cuts.Count) { shift += cuts[i].Gap; from = to; }
        }
    }

    // ---- trim animation: the model changes at once; only the drawing glides from where it was to where it is now.
    private const double LayoutAnimationMs = 260;
    private static readonly Windows.UI.ViewManagement.UISettings MotionSettings = new();
    private System.Diagnostics.Stopwatch? _layoutClock;
    private double _animFromHeight;
    private float _animFromOffset;
    private float _drawOffset;

    /// <summary>
    /// Call right after the strokes and height were changed (e.g. by Trim or its undo). The area eases from
    /// <paramref name="fromHeight"/> to its new height while the ink slides from <paramref name="fromOffset"/>
    /// (how far above or below the strokes were drawn a moment ago) to where it now is. Skipped when Windows animations are off.
    /// </summary>
    public void AnimateLayoutFrom(double fromHeight, float fromOffset)
    {
        StopLayoutAnimation();
        bool animate;
        try { animate = MotionSettings.AnimationsEnabled; }
        catch { animate = true; }
        if (!animate || !IsLoaded) return;
        _animFromHeight = Math.Max(fromHeight, BackgroundHeight);
        _animFromOffset = fromOffset;
        _layoutClock = System.Diagnostics.Stopwatch.StartNew();
        CompositionTarget.Rendering += OnLayoutFrame;
        OnLayoutFrame(null, null);
    }

    private void OnLayoutFrame(object? sender, object? e)
    {
        if (_layoutClock is null) return;
        var t = Math.Min(1.0, _layoutClock.Elapsed.TotalMilliseconds / LayoutAnimationMs);
        var k = Core.Ink.Motion.EaseOutCubic(t);
        var target = Math.Max(Block.Height, BackgroundHeight);
        ShowHeight(_animFromHeight + (target - _animFromHeight) * k);
        _drawOffset = (float)(_animFromOffset * (1 - k));
        _canvas.Invalidate();
        if (t >= 1) StopLayoutAnimation();
    }

    private void StopLayoutAnimation()
    {
        if (_layoutClock is null) return;
        _layoutClock = null;
        CompositionTarget.Rendering -= OnLayoutFrame;
        _drawOffset = 0;
        ShowHeight(Math.Max(Block.Height, BackgroundHeight));
        _canvas.Invalidate();
    }

    /// <summary>Makes room below the lowest stroke so you can keep writing.</summary>
    /// <param name="most">Don't add empty room past this height (the end of a sheet of paper with more pages after it).</param>
    public void GrowToFit(double padding = 140, double most = double.PositiveInfinity)
    {
        if (OnPaper)
        {
            // A PDF page is as long as it is; only ink that runs off its end needs more.
            var bottom = Core.Ink.InkGeometry.MaxY(Block.Strokes);
            if (bottom > Math.Max(Block.Height, BackgroundHeight)) SetHeight(bottom + 16);
            return;
        }
        var needed = Core.Ink.InkGeometry.MaxY(Block.Strokes) + 40;
        if (needed > Block.Height - 40)
        {
            var height = Math.Min(needed + padding, Math.Max(most, needed - 32));
            if (height > Block.Height) SetHeight(height);
        }
    }

    public void Redraw() => _canvas.Invalidate();

    private void OnDraw(CanvasControl sender, CanvasDrawEventArgs args)
    {
        var ds = args.DrawingSession;
        if (_shownGaps <= 0)
        {
            if (_drawOffset != 0) ds.Transform = System.Numerics.Matrix3x2.CreateTranslation(0, _drawOffset);
            DrawStrokes(ds, float.MinValue, float.MaxValue);
            return;
        }
        // Over several sheets of paper: each sheet's part of the drawing, moved down to that sheet and cut at its edges.
        double from = 0, shift = 0, width = Math.Max(1, sender.ActualWidth), end = Math.Max(1, FlowHeight);
        for (var i = 0; i <= _pageCuts.Count && from < end; i++)
        {
            var to = i < _pageCuts.Count ? Math.Min(end, _pageCuts[i].Y) : end;
            if (to > from)
            {
                ds.Transform = System.Numerics.Matrix3x2.Identity;
                using (ds.CreateLayer(1f, new Windows.Foundation.Rect(0, from + shift, width, to - from)))
                {
                    ds.Transform = System.Numerics.Matrix3x2.CreateTranslation(0, (float)shift + _drawOffset);
                    DrawStrokes(ds, (float)from - _drawOffset, (float)to - _drawOffset);
                }
            }
            if (i < _pageCuts.Count) { shift += _pageCuts[i].Gap; from = _pageCuts[i].Y; }
        }
    }

    /// <summary>Draws the strokes that reach into this part of the area (block coordinates).</summary>
    private void DrawStrokes(Microsoft.Graphics.Canvas.CanvasDrawingSession ds, float top, float bottom)
    {
        foreach (var s in Block.Strokes)
        {
            if (top > float.MinValue)
            {
                var b = Core.Ink.InkGeometry.Bounds(s).Inflate(8);
                if (b.Bottom < top || b.Y > bottom) continue;
            }
            if (Selected.Contains(s))
            {
                // Selected strokes get a soft accent halo underneath.
                var halo = s.Clone();
                halo.Color = 0x551F5FE0;
                halo.Width = s.Width + 6;
                halo.Uniform = true; halo.Fill = 0;
                halo.Tool = StrokeTool.Pen;
                InkRenderer.DrawStroke(ds, halo, adaptive: false);
            }
            InkRenderer.DrawStroke(ds, s, adaptive: s.Points.Count == 0 || AdaptsInkAt(s.Points[0].X, s.Points[0].Y));
        }
    }
}

/// <summary>An image (pasted, inserted or imported from Markdown).</summary>
public sealed class ImageBlockView : Grid, IBlockView
{
    public Block Block { get; }
    public FrameworkElement Element => this;
    public BlockHandle Handle { get; }

    public ImageBlockView(Block block, IBlockHost host)
    {
        Block = block;
        Margin = new Thickness(28, 6, 0, 6);
        HorizontalAlignment = HorizontalAlignment.Left;
        if (block.ImagePath is not null && File.Exists(App.Library.ResolveAttachment(block.ImagePath)))
        {
            var bmp = new BitmapImage(new Uri(App.Library.ResolveAttachment(block.ImagePath)));
            var img = new Image { Source = bmp, Stretch = Stretch.Uniform, MaxWidth = PageLayout.ContentWidth - 28, HorizontalAlignment = HorizontalAlignment.Left };
            bmp.ImageOpened += (_, _) =>
            {
                if (block.ImageWidth == 0)
                {
                    block.ImageWidth = bmp.PixelWidth;
                    block.ImageHeight = bmp.PixelHeight;
                    host.BlockChanged(block);
                }
            };
            Children.Add(new Border { CornerRadius = new CornerRadius(6), Child = img });
        }
        else
        {
            Children.Add(new TextBlock { Text = "Image not found", Foreground = Palette.TextSecondary });
        }
        // In the 28 DIP margin left of the image, lined up with the grips of text blocks.
        Handle = new BlockHandle(this, host) { Margin = new Thickness(-26, 2, 0, 0) };
        Children.Add(Handle);
        Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        PointerEntered += (_, _) => Handle.SetPointerOver(true);
        PointerExited += (_, _) => Handle.SetPointerOver(false);
        ContextRequested += (_, e) =>
        {
            host.ShowBlockMenu(this, this);
            e.Handled = true;
        };
    }
}

/// <summary>A horizontal rule.</summary>
public sealed class DividerBlockView : Grid, IBlockView
{
    public Block Block { get; }
    public FrameworkElement Element => this;
    public BlockHandle Handle { get; }

    public DividerBlockView(Block block, IBlockHost host)
    {
        Block = block;
        Height = 24;
        Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        Children.Add(new Border
        {
            Height = 1, Margin = new Thickness(28, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
            Background = Palette.Get("DividerStrokeColorDefaultBrush"),
        });
        Handle = new BlockHandle(this, host) { Margin = new Thickness(2, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        Children.Add(Handle);
        PointerEntered += (_, _) => Handle.SetPointerOver(true);
        PointerExited += (_, _) => Handle.SetPointerOver(false);
        ContextRequested += (_, e) =>
        {
            host.ShowBlockMenu(this, this);
            e.Handled = true;
        };
    }
}
