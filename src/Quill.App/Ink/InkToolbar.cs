using System.Numerics;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Quill.App.Controls;
using Quill.Core.Ink;
using Quill.Core.Model;
using Windows.Foundation;

namespace Quill.App.Ink;

/// <summary>
/// The floating ink toolbar: grip | + | undo, redo | pen, highlighter, eraser, line, shapes, lasso | three colours |
/// move, more. Drag it by the grip to the top, bottom, left or right edge (it springs into place); tap the grip
/// to shrink it to a preview of the current tool. Tapping an already selected tool or colour opens its options.
/// </summary>
public sealed class InkToolbar : UserControl
{
    private sealed record ToolItem(Button Button, Border Pill, Icon Icon, Border? ColorBar);

    private readonly InkToolState _state;
    private readonly UndoStack _undo;
    private readonly FlyoutBase _moreMenu;
    private readonly Border _frame;
    private readonly Visual _visual;
    private readonly Dictionary<InkTool, ToolItem> _tools = new();
    private StackPanel? _colors;
    private Button? _undoButton, _redoButton;
    private Icon? _previewIcon;
    private Border? _previewColor;
    private Button? _modeButton;
    private Border? _modePill;
    private Icon? _modeIcon;
    private bool _collapsed;
    private bool _built;
    private ToolbarDock _builtDock;
    private bool _syncing;
    private bool _hostHooked;

    // Dragging (host coordinates)
    private bool _dragging, _dragMoved;
    private Point _dragStart, _dragOrigin;
    private Vector2 _dragOffset;

    public event Action? AddDrawingAreaRequested;
    public event Action? AddDividerRequested;
    public event Action? ImportPdfRequested;
    public event Action? ImportMarkdownRequested;
    public event Action? InsertImageRequested;

    public InkToolbar(InkToolState state, UndoStack undo, FlyoutBase moreMenu)
    {
        _state = state;
        _undo = undo;
        _moreMenu = moreMenu;

        _frame = new Border
        {
            CornerRadius = new CornerRadius(16),
            Padding = new Thickness(4),
            Background = Res("AcrylicInAppFillColorDefaultBrush", "LayerFillColorDefaultBrush"),
            BorderBrush = Res("CardStrokeColorDefaultBrush"),
            BorderThickness = new Thickness(1),
            Shadow = new ThemeShadow(),
            Translation = new Vector3(0, 0, 24),
        };
        Content = _frame;
        Resources.ThemeDictionaries["Light"] = Palette.LightToolbarButtons();
        Resources.ThemeDictionaries["Default"] = new ResourceDictionary();

        _visual = ElementCompositionPreview.GetElementVisual(this);
        ElementCompositionPreview.SetIsTranslationEnabled(this, true);
        _aside = new EdgeSlide(this);

        _state.Changed += Sync;
        _undo.Changed += Sync;
        ActualThemeChanged += (_, _) =>
        {
            // The colour swatches show ink as it looks on this theme. The page sets this flag too, but its handler can
            // run after this one, which left last theme's swatch colours (a black pen showing black on the dark bar).
            InkRenderer.DarkMode = ActualTheme == ElementTheme.Dark;
            Build(false);
        };
        Loaded += (_, _) =>
        {
            if (!_hostHooked && Parent is FrameworkElement host)
            {
                host.SizeChanged += (_, _) => ApplyDock();
                _hostHooked = true;
            }
            ApplyDock();
        };
        Build(false);
    }

    private bool IsHorizontal => _state.ToolbarDock is ToolbarDock.Top or ToolbarDock.Bottom;
    private FrameworkElement? Host => Parent as FrameworkElement;
    public bool IsCollapsed => _collapsed;

    /// <summary>The button that switches between writing beside and over text, for the tour. The whole bar while it's shrunk.</summary>
    public FrameworkElement WriteOverTextTarget => _modeButton ?? (FrameworkElement)this;

    /// <summary>The Select tool's button, for the tour. The whole bar while it's shrunk.</summary>
    public FrameworkElement SelectTarget => _tools.TryGetValue(InkTool.Lasso, out var select) ? select.Button : this;

    // =====================================================================================  building

    private void Build(bool animate)
    {
        _tools.Clear();
        _colors = null;
        _undoButton = _redoButton = null;
        _previewIcon = null;
        _previewColor = null;
        _modeButton = null; _modePill = null; _modeIcon = null;
        var horizontal = IsHorizontal;
        var orientation = horizontal ? Orientation.Horizontal : Orientation.Vertical;
        var row = new StackPanel { Orientation = orientation, Spacing = 2 };
        row.Children.Add(Grip(horizontal));

        if (_collapsed)
        {
            row.Children.Add(PreviewButton());
        }
        else
        {
            var add = PlainButton(IconPaths.Plus, "Add a drawing area, divider, image, PDF or Markdown", null, AddFlyout());
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(add, "ToolbarAdd"); // for the UI stress tests
            row.Children.Add(add);
            _undoButton = PlainButton(IconPaths.Undo, ToolShortcuts.Tip("Undo", "Ctrl+Z"), (_, _) => _undo.Undo());
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(_undoButton, "ToolbarUndo"); // for the UI stress tests
            _redoButton = PlainButton(IconPaths.Redo, ToolShortcuts.Tip("Redo", "Ctrl+Y"), (_, _) => _undo.Redo());
            row.Children.Add(_undoButton);
            row.Children.Add(_redoButton);
            row.Children.Add(Separator(horizontal));

            row.Children.Add(ToolButton(InkTool.Pen, IconPaths.Pen, ToolShortcuts.Tip("Pen (tap again for style and size)", ToolShortcuts.Pen), PenFlyout(), colorBar: true));
            row.Children.Add(ToolButton(InkTool.Highlighter, IconPaths.Highlighter, ToolShortcuts.Tip("Highlighter (tap again for size)", ToolShortcuts.Highlighter), HighlighterFlyout(), colorBar: true));
            row.Children.Add(ToolButton(InkTool.Eraser, IconPaths.Eraser, ToolShortcuts.Tip("Eraser (tap again for size; or flip the pen)", ToolShortcuts.Eraser), EraserFlyout()));
            row.Children.Add(ToolButton(InkTool.Line, IconPaths.Line, ToolShortcuts.Tip("Straight line (or hold the pen button while writing)", ToolShortcuts.Line), null));
            row.Children.Add(ToolButton(InkTool.Shape, ShapeIcon(_state.Shape), ToolShortcuts.Tip("Shapes (tap again to pick)", ToolShortcuts.Shape), ShapeFlyout()));
            row.Children.Add(ToolButton(InkTool.Lasso, LassoIcon(_state.LassoMode), ToolShortcuts.Tip("Select (tap again for lasso or rectangle)", ToolShortcuts.Select), LassoFlyout()));
            row.Children.Add(Separator(horizontal));

            _colors = new StackPanel { Orientation = orientation, Spacing = 2, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            row.Children.Add(_colors);
            row.Children.Add(Separator(horizontal));

            row.Children.Add(ModeButton());
            var more = PlainButton(IconPaths.More, "More", null, _moreMenu);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(more, "ToolbarMore"); // for the UI stress tests
            row.Children.Add(more);
        }

        var scroller = new ScrollViewer
        {
            Content = row,
            HorizontalScrollBarVisibility = horizontal ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = horizontal ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto,
            HorizontalScrollMode = horizontal ? ScrollMode.Auto : ScrollMode.Disabled,
            VerticalScrollMode = horizontal ? ScrollMode.Disabled : ScrollMode.Auto,
        };
        _frame.Child = scroller;
        _built = true;
        _builtDock = _state.ToolbarDock;
        Sync();

        if (animate) PopIn(scroller);
    }

    /// <summary>A spring "pop" for content that just appeared (Apple-style).</summary>
    private static void PopIn(FrameworkElement el)
    {
        el.Loaded += OnLoaded;

        static void OnLoaded(object sender, RoutedEventArgs e)
        {
            var el = (FrameworkElement)sender;
            el.Loaded -= OnLoaded;
            var v = ElementCompositionPreview.GetElementVisual(el);
            var c = v.Compositor;
            v.CenterPoint = new Vector3((float)el.ActualWidth / 2, (float)el.ActualHeight / 2, 0);
            v.Scale = new Vector3(0.82f, 0.82f, 1);
            v.Opacity = 0;
            var spring = c.CreateSpringVector3Animation();
            spring.FinalValue = Vector3.One;
            spring.DampingRatio = 0.62f;
            spring.Period = TimeSpan.FromMilliseconds(55);
            v.StartAnimation("Scale", spring);
            var fade = c.CreateScalarKeyFrameAnimation();
            fade.InsertKeyFrame(1, 1);
            fade.Duration = TimeSpan.FromMilliseconds(160);
            v.StartAnimation("Opacity", fade);
        }
    }

    private void Sync()
    {
        if (_syncing) return;
        _syncing = true;
        try
        {
            if (_built && _builtDock != _state.ToolbarDock)
            {
                _syncing = false;
                Build(false);
                ApplyDock();
                return;
            }
            ApplyDock();
            var accent = Res("AccentTextFillColorPrimaryBrush", "AccentFillColorDefaultBrush");
            foreach (var (tool, item) in _tools)
            {
                var selected = _state.Tool == tool;
                item.Pill.Opacity = selected ? 1 : 0;
                item.Icon.Tint = selected ? accent : null;
            }
            if (_tools.TryGetValue(InkTool.Pen, out var pen) && pen.ColorBar is not null)
                pen.ColorBar.Background = Swatch(InkRenderer.DisplayColor(_state.PenColor));
            if (_tools.TryGetValue(InkTool.Highlighter, out var hl) && hl.ColorBar is not null)
                hl.ColorBar.Background = Swatch(_state.HighlighterColor);
            if (_tools.TryGetValue(InkTool.Shape, out var shape)) shape.Icon.SetData(ShapeIcon(_state.Shape));
            if (_tools.TryGetValue(InkTool.Lasso, out var lasso)) lasso.Icon.SetData(LassoIcon(_state.LassoMode));
            if (_modeButton is not null && _modePill is not null && _modeIcon is not null)
            {
                var over = _state.WriteOverText;
                _modePill.Opacity = over ? 1 : 0;
                _modeIcon.SetData(over ? IconPaths.WriteOverText : IconPaths.DrawingArea);
                _modeIcon.Tint = over ? accent : null;
                ToolTipService.SetToolTip(_modeButton, ToolShortcuts.Tip(over
                    ? "Writing on top of text (tap to write only in drawing areas)"
                    : "Writing only in drawing areas (tap to write on top of text)", ToolShortcuts.WriteOverText));
            }
            if (_undoButton is not null) _undoButton.IsEnabled = _undo.CanUndo;
            if (_redoButton is not null) _redoButton.IsEnabled = _undo.CanRedo;
            if (_previewIcon is not null)
            {
                _previewIcon.SetData(ToolIcon(_state.Tool));
                _previewIcon.Tint = accent;
            }
            if (_previewColor is not null)
            {
                _previewColor.Background = Swatch(InkRenderer.DisplayColor(_state.Tool == InkTool.Shape ? _state.ShapeBorder : _state.ActiveColor, _state.Tool != InkTool.Highlighter));
                _previewColor.Visibility = _state.Tool is InkTool.Eraser or InkTool.Lasso ? Visibility.Collapsed : Visibility.Visible;
            }
            BuildColors();
        }
        finally
        {
            _syncing = false;
        }
    }

    // =====================================================================================  docking / dragging

    /// <summary>Space between the page area's left edge and a toolbar docked there.</summary>
    public const double LeftMargin = 12;
    private readonly EdgeSlide _aside;
    private double _leftShift;
    private ToolbarDock? _shiftedDock;

    /// <summary>Moves a toolbar docked on the left further right, to make room for something at the edge. 0 puts it back.</summary>
    /// <param name="slide">False when the page area moves in the same moment, to put it there at once.</param>
    public void ShiftFromLeft(double shift, bool slide)
    {
        if (_leftShift == shift) return;
        _leftShift = shift;
        if (_state.ToolbarDock != ToolbarDock.Left) return;
        if (slide) _aside.To(shift, leaving: shift == 0);
        else _aside.Jump(shift);
    }

    /// <summary>Positions the toolbar against its edge of the page area.</summary>
    public void ApplyDock()
    {
        if (_state.ToolbarDock != _shiftedDock)
        {
            _shiftedDock = _state.ToolbarDock;
            _aside.Jump(_shiftedDock == ToolbarDock.Left ? _leftShift : 0);
        }
        switch (_state.ToolbarDock)
        {
            case ToolbarDock.Top:
                HorizontalAlignment = HorizontalAlignment.Center; VerticalAlignment = VerticalAlignment.Top;
                Margin = new Thickness(12, 10, 12, 0);
                break;
            case ToolbarDock.Bottom:
                HorizontalAlignment = HorizontalAlignment.Center; VerticalAlignment = VerticalAlignment.Bottom;
                Margin = new Thickness(12, 0, 12, 18);
                break;
            case ToolbarDock.Left:
                HorizontalAlignment = HorizontalAlignment.Left; VerticalAlignment = VerticalAlignment.Center;
                Margin = new Thickness(LeftMargin, 12, 0, 12);
                break;
            case ToolbarDock.Right:
                HorizontalAlignment = HorizontalAlignment.Right; VerticalAlignment = VerticalAlignment.Center;
                Margin = new Thickness(0, 12, 22, 12);
                break;
        }
        if (Host is { } host && host.ActualWidth > 0)
        {
            MaxWidth = Math.Max(120, host.ActualWidth - 24);
            MaxHeight = Math.Max(120, host.ActualHeight - 24);
        }
    }

    private FrameworkElement Grip(bool horizontal)
    {
        var lines = new StackPanel
        {
            Orientation = horizontal ? Orientation.Horizontal : Orientation.Vertical,
            Spacing = 3,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        for (int i = 0; i < 2; i++)
        {
            lines.Children.Add(new Rectangle
            {
                Width = horizontal ? 2.5 : 16, Height = horizontal ? 16 : 2.5, RadiusX = 1.25, RadiusY = 1.25,
                Fill = Res("GripFill"),
            });
        }
        var grip = new Border
        {
            Width = horizontal ? 22 : 40, Height = horizontal ? 40 : 22,
            Background = new SolidColorBrush(Colors.Transparent),
            Child = lines,
        };
        ToolTipService.SetToolTip(grip, _collapsed ? "Tap to open the toolbar, drag to move it" : "Drag to move the toolbar, tap to shrink it");

        grip.PointerEntered += (_, _) => ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.SizeAll);
        grip.PointerExited += (_, _) => { if (!_dragging) ProtectedCursor = null; };
        grip.PointerPressed += (_, e) =>
        {
            if (Host is not { } host) return;
            _dragging = true;
            _dragMoved = false;
            _dragStart = e.GetCurrentPoint(host).Position;
            _dragOrigin = TransformToVisual(host).TransformPoint(new Point(0, 0));
            _dragOffset = Vector2.Zero;
            grip.CapturePointer(e.Pointer);
            SpringScale(1.05f);
            e.Handled = true;
        };
        grip.PointerMoved += (_, e) =>
        {
            if (!_dragging || Host is not { } host) return;
            var p = e.GetCurrentPoint(host).Position;
            _dragOffset = new Vector2((float)(p.X - _dragStart.X), (float)(p.Y - _dragStart.Y));
            if (_dragOffset.Length() > 6) _dragMoved = true;
            if (_dragMoved)
            {
                _visual.StopAnimation("Translation");
                _visual.Properties.InsertVector3("Translation", new Vector3(_dragOffset, 0));
            }
            e.Handled = true;
        };
        void End(Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
        {
            if (!_dragging) return;
            _dragging = false;
            grip.ReleasePointerCapture(e.Pointer);
            ProtectedCursor = null;
            SpringScale(1f);
            if (_dragMoved && Host is { } host) DropAt(e.GetCurrentPoint(host).Position);
            else if (!_dragMoved) SetCollapsed(!_collapsed);
            e.Handled = true;
        }
        grip.PointerReleased += (_, e) => End(e);
        grip.PointerCanceled += (_, e) => End(e);
        grip.PointerCaptureLost += (_, e) => End(e);
        return grip;
    }

    /// <summary>Snaps to the edge nearest the drop point and springs from where it was dropped into its new place.</summary>
    private void DropAt(Point p)
    {
        if (Host is not { } host || host.ActualWidth <= 0 || host.ActualHeight <= 0) return;
        double w = host.ActualWidth, h = host.ActualHeight;
        var candidates = new[]
        {
            (Dock: ToolbarDock.Left, D: p.X / w),
            (Dock: ToolbarDock.Right, D: (w - p.X) / w),
            (Dock: ToolbarDock.Top, D: p.Y / h),
            (Dock: ToolbarDock.Bottom, D: (h - p.Y) / h),
        };
        var dock = candidates.MinBy(c => c.D).Dock;

        var oldCenter = new Vector2(
            (float)(_dragOrigin.X + _dragOffset.X + ActualWidth / 2),
            (float)(_dragOrigin.Y + _dragOffset.Y + ActualHeight / 2));

        _visual.StopAnimation("Translation");
        _visual.Properties.InsertVector3("Translation", Vector3.Zero);
        if (dock != _state.ToolbarDock) _state.SetToolbarDock(dock); // rebuilds for the new orientation
        ApplyDock();
        UpdateLayout();

        var origin = TransformToVisual(host).TransformPoint(new Point(0, 0));
        var newCenter = new Vector2((float)(origin.X + ActualWidth / 2), (float)(origin.Y + ActualHeight / 2));
        var delta = oldCenter - newCenter;
        _visual.Properties.InsertVector3("Translation", new Vector3(delta, 0));

        var spring = _visual.Compositor.CreateSpringVector3Animation();
        spring.FinalValue = Vector3.Zero;
        spring.DampingRatio = 0.7f;
        spring.Period = TimeSpan.FromMilliseconds(60);
        _visual.StartAnimation("Translation", spring);
    }

    private void SpringScale(float to)
    {
        _visual.CenterPoint = new Vector3((float)ActualWidth / 2, (float)ActualHeight / 2, 0);
        var spring = _visual.Compositor.CreateSpringVector3Animation();
        spring.FinalValue = new Vector3(to, to, 1);
        spring.DampingRatio = 0.6f;
        spring.Period = TimeSpan.FromMilliseconds(45);
        _visual.StartAnimation("Scale", spring);
    }

    // =====================================================================================  collapsing

    public void SetCollapsed(bool collapsed)
    {
        if (_collapsed == collapsed) return;
        _collapsed = collapsed;
        Build(true);
    }

    private Button PreviewButton()
    {
        _previewIcon = new Icon(ToolIcon(_state.Tool), 20);
        _previewColor = new Border
        {
            Width = 14, Height = 14, CornerRadius = new CornerRadius(4),
            BorderBrush = Res("ControlStrokeColorDefaultBrush"), BorderThickness = new Thickness(1),
        };
        var content = new StackPanel
        {
            Orientation = IsHorizontal ? Orientation.Horizontal : Orientation.Vertical,
            Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Children = { _previewIcon, _previewColor },
        };
        var b = new Button
        {
            Content = content, Padding = new Thickness(10, 8, 10, 8),
            Background = new SolidColorBrush(Colors.Transparent), BorderThickness = new Thickness(0), CornerRadius = new CornerRadius(12),
        };
        ToolTipService.SetToolTip(b, "Show the toolbar");
        b.Click += (_, _) => SetCollapsed(false);
        return b;
    }

    // =====================================================================================  colours

    private (InkTool, bool, string) _shownColors;

    private void BuildColors()
    {
        if (_colors is null) return;
        // Opening a page syncs the toolbar too: making the same swatches again would make them flicker.
        var showing = (_state.Tool, InkRenderer.DarkMode, _state.Tool == InkTool.Shape
            ? $"{_state.ShapeBorder} {_state.ShapeFill} {string.Join(' ', _state.ShapePresets)}"
            : $"{_state.ActiveColor} {string.Join(' ', _state.ActivePresets)}");
        if (_colors.Children.Count > 0 && _shownColors == showing) return;
        _shownColors = showing;
        _colors.Children.Clear();
        if (_state.Tool == InkTool.Shape)
        {
            var foundPair = false;
            for (int i = 0; i < _state.ShapePresets.Length; i++)
            {
                var (border, fill) = _state.ShapePresets[i];
                var selected = !foundPair && border == _state.ShapeBorder && fill == _state.ShapeFill;
                foundPair |= selected;
                _colors.Children.Add(ShapeSquare(i, border, fill, selected));
            }
            return;
        }
        var presets = _state.ActivePresets;
        var active = _state.ActiveColor;
        var adaptive = _state.Tool != InkTool.Highlighter;
        var showSelection = _state.Tool is not (InkTool.Eraser or InkTool.Lasso);
        var found = false;
        for (int i = 0; i < presets.Length; i++)
        {
            var selected = showSelection && !found && presets[i] == active;
            found |= selected;
            _colors.Children.Add(ColorSquare(i, presets[i], selected, adaptive));
        }
    }

    private Button ColorSquare(int index, uint argb, bool selected, bool adaptive)
    {
        var square = new Border
        {
            Width = 22, Height = 22, CornerRadius = new CornerRadius(6),
            Background = Swatch(InkRenderer.DisplayColor(argb, adaptive)),
            BorderBrush = Res("ControlStrokeColorDefaultBrush"), BorderThickness = new Thickness(1),
        };
        var ring = new Border
        {
            Width = 32, Height = 32, CornerRadius = new CornerRadius(9),
            BorderThickness = new Thickness(2),
            BorderBrush = selected ? Res("AccentFillColorDefaultBrush") : new SolidColorBrush(Colors.Transparent),
            Child = square,
        };
        var b = new Button
        {
            Content = ring, Width = 38, Height = 38, Padding = new Thickness(0),
            Background = new SolidColorBrush(Colors.Transparent), BorderThickness = new Thickness(0), CornerRadius = new CornerRadius(10),
        };
        ToolTipService.SetToolTip(b, selected ? "Tap again to change this colour" : "Colour");
        b.Click += (_, _) =>
        {
            if (selected) ShowColorEditor(b, index, argb);
            else _state.SetColor(argb);
        };
        return b;
    }

    /// <summary>A shape colour pair: the square's border is the shape's border, its inside the (translucent) fill.</summary>
    private Button ShapeSquare(int index, uint border, uint fill, bool selected)
    {
        var square = new Border
        {
            Width = 22, Height = 22, CornerRadius = new CornerRadius(6),
            Background = fill == 0 ? new SolidColorBrush(Colors.Transparent) : new SolidColorBrush(InkRenderer.ToColor(InkRenderer.DisplayColor(fill))),
            BorderBrush = Swatch(InkRenderer.DisplayColor(border)), BorderThickness = new Thickness(2.5),
        };
        var ring = new Border
        {
            Width = 32, Height = 32, CornerRadius = new CornerRadius(9), BorderThickness = new Thickness(2),
            BorderBrush = selected ? Res("AccentFillColorDefaultBrush") : new SolidColorBrush(Colors.Transparent),
            Child = square,
        };
        var b = new Button
        {
            Content = ring, Width = 38, Height = 38, Padding = new Thickness(0),
            Background = new SolidColorBrush(Colors.Transparent), BorderThickness = new Thickness(0), CornerRadius = new CornerRadius(10),
        };
        ToolTipService.SetToolTip(b, selected ? "Tap again to change border and fill" : "Shape border and fill");
        b.Click += (_, _) =>
        {
            if (selected) ShowShapeColorEditor(b, index, border, fill);
            else _state.SetShapeColors(border, fill);
        };
        return b;
    }

    private void ShowShapeColorEditor(FrameworkElement anchor, int index, uint border, uint fill)
    {
        uint newBorder = border, newFill = fill;
        var newWidth = _state.ShapeWidth;
        var preview = new Border
        {
            Width = 44, Height = 44, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(3),
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        void UpdatePreview()
        {
            preview.BorderBrush = Swatch(InkRenderer.DisplayColor(newBorder));
            preview.BorderThickness = new Thickness(Math.Clamp(newWidth, 1, 12));
            preview.Background = newFill == 0 ? new SolidColorBrush(Colors.Transparent) : new SolidColorBrush(InkRenderer.ToColor(InkRenderer.DisplayColor(newFill)));
        }
        UpdatePreview();

        VariableSizedWrapGrid Grid(Action<uint> pick, bool translucent)
        {
            var g = new VariableSizedWrapGrid { Orientation = Orientation.Horizontal, MaximumRowsOrColumns = 6, ItemWidth = 34, ItemHeight = 34 };
            foreach (var c in QuickColors)
            {
                var col = translucent ? (c & 0x00FFFFFF) | 0x40000000 : c;
                if (translucent && c == 0xFF000000) col = 0x40808080; // grey rather than murky black
                var q = new Button
                {
                    Width = 28, Height = 28, Padding = new Thickness(0), CornerRadius = new CornerRadius(6),
                    Background = new SolidColorBrush(InkRenderer.ToColor(col)), BorderBrush = Res("ControlStrokeColorDefaultBrush"), BorderThickness = new Thickness(1),
                };
                q.Click += (_, _) => { pick(col); UpdatePreview(); };
                g.Children.Add(q);
            }
            return g;
        }

        var noFill = new Button { Content = "No fill", Padding = new Thickness(10, 4, 10, 4) };
        noFill.Click += (_, _) => { newFill = 0; UpdatePreview(); };
        var done = new Button { Content = "Use colours", HorizontalAlignment = HorizontalAlignment.Right, Style = (Style)Application.Current.Resources["AccentButtonStyle"] };
        var panel = new StackPanel { Spacing = 8, Width = 230 };
        var strong = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"];
        panel.Children.Add(preview);
        panel.Children.Add(new TextBlock { Text = "Border", Style = strong });
        panel.Children.Add(Grid(c => newBorder = c, false));
        var weightLabel = new TextBlock { Text = $"Border weight ({newWidth:0.#})", Style = strong };
        var weight = new Slider
        {
            Minimum = InkToolState.MinShapeWidth, Maximum = InkToolState.MaxShapeWidth, StepFrequency = 0.5, Value = newWidth,
        };
        ToolTipService.SetToolTip(weight, "Border thickness for new shapes");
        weight.ValueChanged += (_, e) =>
        {
            newWidth = (float)e.NewValue;
            weightLabel.Text = $"Border weight ({newWidth:0.#})";
            UpdatePreview();
        };
        panel.Children.Add(weightLabel);
        panel.Children.Add(weight);
        panel.Children.Add(new TextBlock { Text = "Fill (see-through)", Style = strong });
        panel.Children.Add(Grid(c => newFill = c, true));
        panel.Children.Add(noFill);
        panel.Children.Add(done);
        var flyout = new Flyout { Content = panel };
        done.Click += (_, _) => { _state.SetShapePreset(index, newBorder, newFill, newWidth); flyout.Hide(); };
        flyout.ShowAt(anchor);
    }

    private static readonly uint[] QuickColors =
    {
        0xFF000000, 0xFF5F6368, 0xFF1F5FE0, 0xFF0B8BD9, 0xFF1E9E4A, 0xFF7CB342,
        0xFFE02020, 0xFFF08C1E, 0xFFFFE600, 0xFF9C27B0, 0xFFFF7AD9, 0xFF795548,
    };

    private void ShowColorEditor(FrameworkElement anchor, int index, uint current)
    {
        var picker = new ColorPicker
        {
            Color = InkRenderer.ToColor(current | 0xFF000000),
            IsAlphaEnabled = false,
            IsMoreButtonVisible = false,
            IsColorChannelTextInputVisible = false,
            IsHexInputVisible = true,
        };
        var quick = new VariableSizedWrapGrid { Orientation = Orientation.Horizontal, MaximumRowsOrColumns = 6, ItemWidth = 34, ItemHeight = 34 };
        foreach (var c in QuickColors)
        {
            var q = new Button
            {
                Width = 28, Height = 28, Padding = new Thickness(0), CornerRadius = new CornerRadius(6),
                Background = Swatch(c), BorderBrush = Res("ControlStrokeColorDefaultBrush"), BorderThickness = new Thickness(1),
            };
            var color = c;
            q.Click += (_, _) => picker.Color = InkRenderer.ToColor(color);
            quick.Children.Add(q);
        }
        var done = new Button { Content = "Use colour", HorizontalAlignment = HorizontalAlignment.Right, Style = (Style)Application.Current.Resources["AccentButtonStyle"] };
        var panel = new StackPanel { Spacing = 10, Width = 300 };
        panel.Children.Add(new TextBlock { Text = "Change this colour", Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"] });
        panel.Children.Add(quick);
        panel.Children.Add(picker);
        panel.Children.Add(done);
        var flyout = new Flyout { Content = new ScrollViewer { Content = panel, MaxHeight = 640 } };
        done.Click += (_, _) =>
        {
            var col = picker.Color;
            _state.SetPreset(index, Core.Export.InkColors.Join(255, col.R, col.G, col.B));
            flyout.Hide();
        };
        flyout.ShowAt(anchor);
    }

    // =====================================================================================  buttons

    private Button ToolButton(InkTool tool, string icon, string tip, FlyoutBase? options, bool colorBar = false)
    {
        var pill = new Border
        {
            CornerRadius = new CornerRadius(10),
            Background = Res("ToolSelectedFill"),
            Opacity = 0,
            OpacityTransition = new ScalarTransition { Duration = TimeSpan.FromMilliseconds(140) },
        };
        var ic = new Icon(icon, 20);
        var grid = new Grid { Width = 40, Height = 40, Children = { pill, ic } };
        Border? bar = null;
        if (colorBar)
        {
            ic.Margin = new Thickness(0, 0, 0, 5);
            bar = new Border
            {
                Width = 14, Height = 3.5, CornerRadius = new CornerRadius(1.75),
                VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 6),
            };
            grid.Children.Add(bar);
        }
        var b = new Button
        {
            Content = grid, Width = 40, Height = 40, Padding = new Thickness(0),
            Background = new SolidColorBrush(Colors.Transparent), BorderThickness = new Thickness(0), CornerRadius = new CornerRadius(10),
        };
        ToolTipService.SetToolTip(b, tip);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(b, "Tool" + tool); // for the UI stress tests
        b.Click += (_, _) =>
        {
            var wasActive = _state.Tool == tool;
            _state.SetTool(tool);
            if (wasActive && options is not null) options.ShowAt(b);
        };
        _tools[tool] = new ToolItem(b, pill, ic, bar);
        return b;
    }

    /// <summary>Switches between writing only in drawing areas and writing anywhere on top of the text.</summary>
    private Button ModeButton()
    {
        _modePill = new Border
        {
            CornerRadius = new CornerRadius(10),
            Background = Res("ToolSelectedFill"),
            Opacity = 0,
            OpacityTransition = new ScalarTransition { Duration = TimeSpan.FromMilliseconds(140) },
        };
        _modeIcon = new Icon(IconPaths.DrawingArea, 20);
        _modeButton = new Button
        {
            Content = new Grid { Width = 40, Height = 40, Children = { _modePill, _modeIcon } },
            Width = 40, Height = 40, Padding = new Thickness(0),
            Background = new SolidColorBrush(Colors.Transparent), BorderThickness = new Thickness(0), CornerRadius = new CornerRadius(10),
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(_modeButton, "WriteOverTextButton"); // for the UI stress tests
        _modeButton.Click += (_, _) => _state.SetWriteOverText(!_state.WriteOverText);
        return _modeButton;
    }

    private static Button PlainButton(string icon, string tip, RoutedEventHandler? click, FlyoutBase? flyout = null)
    {
        var b = new Button
        {
            Content = new Icon(icon, 20), Width = 40, Height = 40, Padding = new Thickness(0),
            Background = new SolidColorBrush(Colors.Transparent), BorderThickness = new Thickness(0), CornerRadius = new CornerRadius(10),
        };
        ToolTipService.SetToolTip(b, tip);
        if (click is not null) b.Click += click;
        if (flyout is not null) b.Flyout = flyout;
        return b;
    }

    private static UIElement Separator(bool horizontal) => new Border
    {
        Width = horizontal ? 1 : double.NaN,
        Height = horizontal ? double.NaN : 1,
        Margin = horizontal ? new Thickness(5, 9, 5, 9) : new Thickness(9, 5, 9, 5),
        Background = Res("DividerStrokeColorDefaultBrush"),
    };

    // =====================================================================================  flyouts

    /// <summary>A small menu of icon + label rows (so menus use the same icon set as the toolbar).</summary>
    private static Flyout ListFlyout(string? title, params (string Icon, string Text, bool Selected, Action Action)[] items)
    {
        var flyout = new Flyout();
        FillList(flyout, title, items);
        return flyout;
    }

    private static void FillList(Flyout flyout, string? title, params (string Icon, string Text, bool Selected, Action Action)[] items)
    {
        var panel = new StackPanel { Spacing = 2, MinWidth = 200 };
        if (title is not null)
            panel.Children.Add(new TextBlock { Text = title, Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"], Margin = new Thickness(8, 0, 8, 6) });
        flyout.Content = panel;
        foreach (var (icon, text, selected, action) in items)
        {
            var ic = new Icon(icon, 18);
            if (selected) ic.Tint = Res("AccentTextFillColorPrimaryBrush", "AccentFillColorDefaultBrush");
            var b = new Button
            {
                Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { ic, new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center } } },
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left,
                Background = selected ? Res("SubtleFillColorSecondaryBrush") : new SolidColorBrush(Colors.Transparent),
                BorderThickness = new Thickness(0), Padding = new Thickness(10, 8, 10, 8), CornerRadius = new CornerRadius(8),
            };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(b, text); // it holds an icon and a label, which screen readers don't join up
            b.Click += (_, _) => { flyout.Hide(); action(); };
            panel.Children.Add(b);
        }
    }

    private Flyout AddFlyout() => ListFlyout(null,
        (IconPaths.DrawingArea, "Drawing area", false, () => AddDrawingAreaRequested?.Invoke()),
        (IconPaths.Divider, "Divider", false, () => AddDividerRequested?.Invoke()),
        (IconPaths.Image, "Image…", false, () => InsertImageRequested?.Invoke()),
        (IconPaths.FilePdf, "Import PDF into this page…", false, () => ImportPdfRequested?.Invoke()),
        (IconPaths.FileText, "Import Markdown into this page…", false, () => ImportMarkdownRequested?.Invoke()));

    private Flyout ShapeFlyout()
    {
        // Rebuilt on open so the tick follows the current shape.
        var host = new Flyout();
        host.Opening += (_, _) => FillList(host, "Shape",
            (IconPaths.Square, "Rectangle", _state.Shape == ShapeKind.Rectangle, () => _state.SetShape(ShapeKind.Rectangle)),
            (IconPaths.Circle, "Ellipse", _state.Shape == ShapeKind.Ellipse, () => _state.SetShape(ShapeKind.Ellipse)),
            (IconPaths.Triangle, "Triangle", _state.Shape == ShapeKind.Triangle, () => _state.SetShape(ShapeKind.Triangle)),
            (IconPaths.Arrow, "Arrow", _state.Shape == ShapeKind.Arrow, () => _state.SetShape(ShapeKind.Arrow)));
        return host;
    }

    private Flyout LassoFlyout()
    {
        var host = new Flyout();
        host.Opening += (_, _) => FillList(host, "Select",
            (IconPaths.Lasso, "Lasso (draw around)", _state.LassoMode == LassoMode.Freeform, () => _state.SetLassoMode(LassoMode.Freeform)),
            (IconPaths.RectSelect, "Rectangle select", _state.LassoMode == LassoMode.Rectangle, () => _state.SetLassoMode(LassoMode.Rectangle)));
        return host;
    }

    private Flyout PenFlyout() => SizeFlyout(
        () => _state.PenSizes, () => _state.PenSizeIndex, _state.SelectPenSize, _state.SetPenWidth,
        0.5, 12, 0.5, dot: 2.2,
        styles: new (string, string, StrokeTool)[]
        {
            (IconPaths.Pen, "Ballpoint", StrokeTool.Pen),
            (IconPaths.Fountain, "Fountain pen (pressure)", StrokeTool.Fountain),
            (IconPaths.Pencil, "Pencil", StrokeTool.Pencil),
        });

    private Flyout HighlighterFlyout() => SizeFlyout(
        () => _state.HighlighterSizes, () => _state.HighlighterSizeIndex, _state.SelectHighlighterSize, _state.SetHighlighterWidth,
        4, 40, 1, dot: 0.7);

    private Flyout EraserFlyout() => SizeFlyout(
        () => _state.EraserSizes, () => _state.EraserSizeIndex, _state.SelectEraserSize, _state.SetEraserWidth,
        2, 48, 1, dot: 0.6, ring: true);

    /// <summary>
    /// Icon-only tool menu: an optional row of styles, three size presets (dots) and a slider that
    /// changes the selected preset. Labels show on hover. Rebuilt on open so it follows the state.
    /// </summary>
    private Flyout SizeFlyout(Func<float[]> sizes, Func<int> selected, Action<int> select, Action<float> edit,
        double min, double max, double step, double dot, bool ring = false, (string Icon, string Tip, StrokeTool Style)[]? styles = null)
    {
        var flyout = new Flyout();
        flyout.Opening += (_, _) => Fill();
        return flyout;

        void Fill()
        {
            var accent = Res("AccentTextFillColorPrimaryBrush", "AccentFillColorDefaultBrush");
            var panel = new StackPanel { Spacing = 8, Width = 3 * 44 + 2 * 6 };
            if (styles is not null)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
                foreach (var (icon, tip, style) in styles)
                {
                    var on = _state.PenStyle == style;
                    var ic = new Icon(icon, 20) { Tint = on ? accent : null };
                    row.Children.Add(Choice(ic, on, tip, () => { _state.SetPenStyle(style); Fill(); }));
                }
                panel.Children.Add(row);
                panel.Children.Add(new Border { Height = 1, Background = Res("DividerStrokeColorDefaultBrush") });
            }

            var values = sizes();
            var sizeRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            string[] names = { "Fine", "Medium", "Bold" };
            for (int i = 0; i < values.Length; i++)
            {
                var index = i;
                var on = selected() == i;
                var d = Math.Clamp(values[i] * dot * 2, 4, 26);
                var fg = on ? accent : Res("TextFillColorPrimaryBrush");
                var shape = new Ellipse
                {
                    Width = d, Height = d,
                    Fill = ring ? null : fg,
                    Stroke = ring ? fg : null, StrokeThickness = ring ? 1.5 : 0,
                };
                sizeRow.Children.Add(Choice(shape, on, $"{names[i]} ({values[i]:0.#}), slide below to change it", () => { select(index); Fill(); }));
            }
            panel.Children.Add(sizeRow);

            var slider = new Slider { Minimum = min, Maximum = max, StepFrequency = step, Value = values[selected()] };
            ToolTipService.SetToolTip(slider, "Size of the selected preset");
            slider.ValueChanged += (_, e) =>
            {
                edit((float)e.NewValue);
                // Resize the selected dot live.
                if (sizeRow.Children[selected()] is Button { Content: Grid g } && g.Children[^1] is Ellipse el)
                    el.Width = el.Height = Math.Clamp(e.NewValue * dot * 2, 4, 26);
            };
            panel.Children.Add(slider);
            flyout.Content = panel;
        }

        Button Choice(FrameworkElement content, bool on, string tip, Action click)
        {
            content.HorizontalAlignment = HorizontalAlignment.Center;
            content.VerticalAlignment = VerticalAlignment.Center;
            var b = new Button
            {
                Content = new Grid { Width = 44, Height = 44, Children = { content } },
                Width = 44, Height = 44, Padding = new Thickness(0),
                Background = on ? Res("SubtleFillColorSecondaryBrush") : new SolidColorBrush(Colors.Transparent),
                BorderThickness = new Thickness(0), CornerRadius = new CornerRadius(10),
            };
            ToolTipService.SetToolTip(b, tip);
            b.Click += (_, _) => click();
            return b;
        }
    }

    // =====================================================================================  helpers

    private static string ShapeIcon(ShapeKind s) => s switch
    {
        ShapeKind.Ellipse => IconPaths.Circle,
        ShapeKind.Triangle => IconPaths.Triangle,
        ShapeKind.Arrow => IconPaths.Arrow,
        _ => IconPaths.Square,
    };

    private static string LassoIcon(LassoMode m) => m == LassoMode.Rectangle ? IconPaths.RectSelect : IconPaths.Lasso;

    private string ToolIcon(InkTool t) => t switch
    {
        InkTool.Highlighter => IconPaths.Highlighter,
        InkTool.Eraser => IconPaths.Eraser,
        InkTool.Line => IconPaths.Line,
        InkTool.Shape => ShapeIcon(_state.Shape),
        InkTool.Lasso => LassoIcon(_state.LassoMode),
        _ => IconPaths.Pen,
    };

    private static SolidColorBrush Swatch(uint argb) => new(InkRenderer.ToColor(argb | 0xFF000000));

    /// <summary>A theme-following brush (see <see cref="Palette"/>).</summary>
    internal static Brush Res(string key, string? fallbackKey = null) => Palette.Get(key, fallbackKey);
}
