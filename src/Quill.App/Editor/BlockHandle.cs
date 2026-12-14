using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace Quill.App.Editor;

/// <summary>
/// The grip beside a block: drag it to move the block up or down the page, or click it for the block's menu.
/// Every kind of block has one (text, drawing areas, images and dividers). It shows while the mouse or the pen
/// hovers over the block (the editor reports pen hover, since the pen goes to its input layer), and while the
/// block has the caret, so a finger can find it too. <see cref="AlwaysVisible"/> keeps it showing at rest.
/// The pen never reaches this button: the editor routes pen presses on it by hand (see PageEditor.BlockHandleAt).
/// </summary>
public sealed class BlockHandle : Button
{
    /// <summary>"GripperBarHorizontal" in Segoe Fluent Icons / MDL2. Escaped so an editor can't drop the private-use character.</summary>
    private const string GripGlyph = "";
    private const double DragThreshold = 6;
    private const double RestOpacity = 0.55;

    private readonly IBlockHost _host;
    private readonly IBlockView _view;
    private bool _pointerOver, _editorHover, _focused;
    private uint? _pointerId;
    private Windows.Foundation.Point _pressedAt;
    private bool _dragging;
    private long _dragEndedAt;

    /// <summary>Show the grip at rest (dimmed), not only on hover.</summary>
    public bool AlwaysVisible { get; init; }

    /// <summary>The grip icon's colour (default: the theme's secondary text colour).</summary>
    public Brush GlyphBrush { init => ((FontIcon)Content).Foreground = value; }

    /// <summary>Tooltip and accessible name, for grips that move more than one block.</summary>
    public string Description
    {
        init
        {
            ToolTipService.SetToolTip(this, value);
            AutomationProperties.SetName(this, value);
        }
    }

    public BlockHandle(IBlockView view, IBlockHost host)
    {
        _view = view;
        _host = host;
        Content = new FontIcon
        {
            Glyph = GripGlyph, FontSize = 14,
            // Theme-following (dark grey in light mode, light grey in dark mode), so it reads on both page colours.
            Foreground = Palette.Get("TextFillColorSecondaryBrush"),
        };
        Width = 24; Height = 24; Padding = new Thickness(0);
        MinWidth = 0; MinHeight = 0;
        VerticalAlignment = VerticalAlignment.Top;
        HorizontalAlignment = HorizontalAlignment.Left;
        CornerRadius = new CornerRadius(4);
        Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        BorderThickness = new Thickness(0);
        // A finger drags the block instead of panning the page.
        ManipulationMode = ManipulationModes.TranslateX | ManipulationModes.TranslateY;
        ToolTipService.SetToolTip(this, "Drag to move · Click for options");
        AutomationProperties.SetName(this, "Move block or open block options");

        Click += (_, _) =>
        {
            // The button raises Click on the release that ends a drag (its own handler runs before ours).
            if (_dragging || Environment.TickCount64 - _dragEndedAt < 400) return;
            _host.ShowBlockMenu(_view, this);
        };

        // The button marks its own pointer events handled, so listen to handled ones too.
        AddHandler(PointerPressedEvent, new PointerEventHandler(OnPressed), true);
        AddHandler(PointerMovedEvent, new PointerEventHandler(OnMoved), true);
        AddHandler(PointerReleasedEvent, new PointerEventHandler(OnReleased), true);
        AddHandler(PointerCanceledEvent, new PointerEventHandler((_, e) => Cancel(e)), true);
        AddHandler(PointerCaptureLostEvent, new PointerEventHandler((_, e) => Cancel(e)), true);
        Loaded += (_, _) => Update();
    }

    /// <summary>The mouse is over the block.</summary>
    public void SetPointerOver(bool over) { _pointerOver = over; Update(); }

    /// <summary>The pen (or any pointer) hovers over the block, as the editor sees it: the pen goes to its input layer, so the block never hears about it.</summary>
    public void SetEditorHover(bool over) { if (_editorHover == over) return; _editorHover = over; Update(); }

    /// <summary>The block has the caret.</summary>
    public void SetFocused(bool focused) { _focused = focused; Update(); }

    /// <summary>Whether the grip is showing now (the editor only routes pen presses to a visible grip).</summary>
    public bool IsShown => Opacity > 0;

    private void Update()
    {
        var active = _pointerOver || _editorHover || _focused || _dragging;
        Opacity = active ? 1 : AlwaysVisible ? RestOpacity : 0;
    }

    private void OnPressed(object sender, PointerRoutedEventArgs e)
    {
        // The pen is handled by the editor's input layer; this is the mouse and touch path.
        if (e.Pointer.PointerDeviceType == PointerDeviceType.Pen) return;
        _pointerId = e.Pointer.PointerId;
        _pressedAt = e.GetCurrentPoint(null).Position;
        _dragging = false;
        var captured = CapturePointer(e.Pointer);
        App.Log($"DIAG grip pressed {e.Pointer.PointerDeviceType} captured={captured}"); // DIAG
    }

    private void OnMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_pointerId != e.Pointer.PointerId) return;
        var p = e.GetCurrentPoint(null).Position;
        if (!_dragging)
        {
            if (Math.Abs(p.X - _pressedAt.X) < DragThreshold && Math.Abs(p.Y - _pressedAt.Y) < DragThreshold) return;
            _dragging = true;
            App.Log("DIAG grip drag starts"); // DIAG
            Update();
            _host.BeginBlockDrag(_view);
        }
        _host.ContinueBlockDrag(e);
        e.Handled = true;
    }

    private void OnReleased(object sender, PointerRoutedEventArgs e)
    {
        App.Log($"DIAG grip released dragging={_dragging} mine={_pointerId == e.Pointer.PointerId}"); // DIAG
        if (_pointerId != e.Pointer.PointerId) return;
        // A plain click leaves the menu to the Click handler.
        if (Finish()) e.Handled = true;
        ReleasePointerCapture(e.Pointer);
    }

    // Losing capture mid-drag (the button releases it on pointer up, or the window loses focus) drops the block where it is.
    private void Cancel(PointerRoutedEventArgs e)
    {
        App.Log($"DIAG grip cancel/capture lost dragging={_dragging} mine={_pointerId == e.Pointer.PointerId}"); // DIAG
        if (_pointerId == e.Pointer.PointerId) Finish();
    }

    private bool Finish()
    {
        _pointerId = null;
        if (!_dragging) return false;
        _dragging = false;
        _dragEndedAt = Environment.TickCount64;
        _host.EndBlockDrag();
        Update();
        return true;
    }
}
