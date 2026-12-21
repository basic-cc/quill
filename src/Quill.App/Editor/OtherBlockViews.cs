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
public sealed class InkBlockView : Grid, IPictureView
{
    private readonly IBlockHost _host;
    private CanvasControl _canvas;
    private bool _canvasReleased;
    private readonly Border _frame;
    private readonly Button _expandButton;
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

    /// <summary>Export the drawing as an image ("png" or "jpg").</summary>
    public event Action<InkBlockView, string>? ExportRequested;

    /// <summary>
    /// Ink on a light background (an imported PDF page) keeps its real colour in dark mode. Ink beside or below the
    /// page is on the dark card, so it adapts. Takes the point where the ink starts, in block coordinates.
    /// </summary>
    public bool AdaptsInkAt(float x, float y) => _background is null || !PictureSize.IsOnPage(Block, x, y);

    public PictureHandle? SizeHandle { get; }
    public double PictureWidth => _background is null ? 0 : PictureSize.PageWidth(Block);
    public double PictureHeight => _background is null ? 0 : BackgroundHeight;

    public void ApplyPictureSize()
    {
        if (_background is null || SizeHandle is null) return;
        _background.Width = PictureWidth;
        // Placed from the right edge: a left margin reaching past this fixed-width grid would get the dot clipped away.
        SizeHandle.Margin = new Thickness(0, Math.Max(0, PictureHeight - PictureHandle.Size + 2), PageLayout.ContentWidth - PictureWidth - PictureHandle.Outside, 0);
        ApplyHeight();
    }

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

        if (block.ImagePath is not null)
        {
            var path = App.Library.ResolveAttachment(block.ImagePath);
            if (File.Exists(path))
            {
                _background = new Image
                {
                    Source = new BitmapImage(new Uri(path)),
                    Stretch = Stretch.Uniform,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Top,
                    Width = PictureSize.PageWidth(block),
                    IsHitTestVisible = false,
                };
                Children.Add(_background);
            }
        }

        _canvas = NewCanvas();
        Children.Add(_canvas);

        // A round + at the bottom edge, shown while the pointer or pen is over the area: tap it for more room.
        _expandButton = new Button
        {
            Content = new Icon(IconPaths.Plus, 16),
            Width = 32, Height = 32, Padding = new Thickness(0), CornerRadius = new CornerRadius(16),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, 8),
            BorderThickness = new Thickness(1), BorderBrush = Palette.Get("CardStrokeColorDefaultBrush"),
            Background = Palette.Get("FooterButtonFill"),
            Opacity = 0,
        };
        ToolTipService.SetToolTip(_expandButton, "Make the drawing area bigger");
        _expandButton.Click += (_, _) => ExpandRequested?.Invoke(this);
        Children.Add(_expandButton);

        // Icons only; the names show as tooltips on hover.
        _selectAllButton = FooterButton(IconPaths.SquareMousePointer, null, "Select all ink in this drawing area", () => SelectAllRequested?.Invoke(this));
        _clearButton = FooterButton(IconPaths.Eraser, null, "Clear: remove all writing in this drawing area", () => ClearRequested?.Invoke(this));
        _trimButton = FooterButton(IconPaths.Trim, null, "Trim: remove the empty space above and below the writing", () => TrimRequested?.Invoke(this));
        _moreMenu = new MenuFlyout();
        var png = new MenuFlyoutItem { Text = "Export drawing as PNG…" };
        png.Click += (_, _) => ExportRequested?.Invoke(this, "png");
        var jpg = new MenuFlyoutItem { Text = "Export drawing as JPEG…" };
        jpg.Click += (_, _) => ExportRequested?.Invoke(this, "jpg");
        _moreMenu.Items.Add(png);
        _moreMenu.Items.Add(jpg);
        _moreButton = FooterButton(IconPaths.More, null, "More", ShowMoreMenu);
        (_deleteButton, _deletePill, _deleteLabel) = DeleteButton();
        ToolTipService.SetToolTip(_moreButton, "More: export as an image");
        _footer = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 4,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
            // Calm at rest in light mode but still readable (icons about 7:1), full strength on hover and in dark mode.
            Margin = new Thickness(0, 0, 8, 10), Opacity = 0.8,
            Children = { _selectAllButton, _clearButton, _trimButton, _moreButton, _deleteButton },
        };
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

        if (_background is not null && block.ImageWidth > 0 && block.ImageHeight > 0)
        {
            SizeHandle = new PictureHandle(this, host) { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
            Children.Add(SizeHandle);
        }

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
        ApplyHeight();
        ApplyPictureSize();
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
    private double FooterRestOpacity => _footer.ActualTheme == ElementTheme.Dark ? 1.0 : 0.8;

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
        _deleteTimer ??= CreateDeleteTimer();
        _deleteTimer?.Stop();
        _deleteTimer?.Start();
    }

    private DispatcherQueueTimer? CreateDeleteTimer()
    {
        var t = DispatcherQueue?.CreateTimer();
        if (t is null) return null;
        t.Interval = TimeSpan.FromSeconds(3);
        t.IsRepeating = false;
        t.Tick += (_, _) => DisarmDelete();
        return t;
    }

    private void DisarmDelete()
    {
        if (!_deleteArmed) return;
        _deleteArmed = false;
        _deleteTimer?.Stop();
        _deletePill.Background = Palette.Solid(0x00000000);
        _deleteLabel.Visibility = Visibility.Collapsed;
        if (_deletePill.Child is StackPanel sp && sp.Children[0] is Icon icon) icon.Tint = null;
        ToolTipService.SetToolTip(_deleteButton, "Delete this drawing area");
        _footer.Opacity = FooterRestOpacity;
    }

    private static Button FooterButton(string icon, string? text, string tip, Action click)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, Children = { new Icon(icon, 14) } };
        if (text is not null) content.Children.Add(new TextBlock { Text = text, FontSize = 12, VerticalAlignment = VerticalAlignment.Center });
        var b = new Button
        {
            Content = content,
            Padding = new Thickness(8, 3, 8, 3), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(0),
            Background = Palette.Get("FooterButtonFill"),
        };
        ToolTipService.SetToolTip(b, tip);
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
        if (Hit(_clearButton, p)) return () => ClearRequested?.Invoke(this);
        if (Hit(_trimButton, p)) return () => TrimRequested?.Invoke(this);
        if (Hit(_selectAllButton, p)) return () => SelectAllRequested?.Invoke(this);
        if (Hit(_moreButton, p)) return ShowMoreMenu;
        if (Hit(_deleteButton, p)) return PressDelete;
        if (Hit(_combineButton, p)) return () => CombineRequested?.Invoke(this);
        if (Hit(_expandButton, p)) return () => ExpandRequested?.Invoke(this);
        return null;
    }

    /// <summary>Shows the + while the pointer or pen is over this area (the editor reports pen hover).</summary>
    public void SetHovered(bool hovered) => _expandButton.Opacity = hovered ? 1 : 0;

    private double BackgroundHeight => PictureSize.PageHeight(Block);

    public void SetHeight(double h)
    {
        Block.Height = Math.Max(80, h);
        ApplyHeight();
    }

    private void ApplyHeight()
    {
        StopLayoutAnimation();
        Height = Math.Max(Block.Height, BackgroundHeight);
        _canvas.Invalidate();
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
        Height = _animFromHeight + (target - _animFromHeight) * k;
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
        Height = Math.Max(Block.Height, BackgroundHeight);
        _canvas.Invalidate();
    }

    /// <summary>Makes room below the lowest stroke so you can keep writing.</summary>
    public void GrowToFit(double padding = 140)
    {
        var needed = Core.Ink.InkGeometry.MaxY(Block.Strokes) + 40;
        if (needed > Block.Height - 40)
        {
            SetHeight(needed + padding);
        }
    }

    public void Redraw() => _canvas.Invalidate();

    private void OnDraw(CanvasControl sender, CanvasDrawEventArgs args)
    {
        var ds = args.DrawingSession;
        if (_drawOffset != 0) ds.Transform = System.Numerics.Matrix3x2.CreateTranslation(0, _drawOffset);
        foreach (var s in Block.Strokes)
        {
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
public sealed class ImageBlockView : Grid, IPictureView
{
    private readonly Image? _image;

    public Block Block { get; }
    public FrameworkElement Element => this;
    public BlockHandle Handle { get; }
    public PictureHandle? SizeHandle { get; }
    public double PictureWidth => _image?.ActualWidth ?? 0;
    public double PictureHeight => _image?.ActualHeight ?? 0;

    public void ApplyPictureSize()
    {
        if (_image is not null) _image.Width = Block.DisplayWidth > 0 ? PictureSize.Clamp(Block, Block.DisplayWidth) : double.NaN;
    }

    public ImageBlockView(Block block, IBlockHost host)
    {
        Block = block;
        Margin = new Thickness(28, 6, 0, 6);
        HorizontalAlignment = HorizontalAlignment.Left;
        if (block.ImagePath is not null && File.Exists(App.Library.ResolveAttachment(block.ImagePath)))
        {
            var bmp = new BitmapImage(new Uri(App.Library.ResolveAttachment(block.ImagePath)));
            _image = new Image { Source = bmp, Stretch = Stretch.Uniform, MaxWidth = PageLayout.ContentWidth - PictureSize.ImageIndent, HorizontalAlignment = HorizontalAlignment.Left };
            ApplyPictureSize();
            bmp.ImageOpened += (_, _) =>
            {
                if (block.ImageWidth == 0)
                {
                    block.ImageWidth = bmp.PixelWidth;
                    block.ImageHeight = bmp.PixelHeight;
                    host.BlockChanged(block);
                }
            };
            Children.Add(new Border { CornerRadius = new CornerRadius(6), Child = _image });
            SizeHandle = new PictureHandle(this, host)
            {
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, -PictureHandle.Outside, -2),
            };
            Children.Add(SizeHandle);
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
