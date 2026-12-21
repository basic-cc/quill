using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace Quill.App.Editor;

/// <summary>A block that shows a picture that can be resized: an image, or a drawing area with a PDF page behind it.</summary>
public interface IPictureView : IBlockView
{
    /// <summary>The size the picture is shown at, in DIPs (0 while it's loading or missing).</summary>
    double PictureWidth { get; }
    double PictureHeight { get; }

    /// <summary>The dot at the picture's bottom right corner, or null if the picture is missing.</summary>
    PictureHandle? SizeHandle { get; }

    /// <summary>Shows the picture at the size its block says, after that changed.</summary>
    void ApplyPictureSize();
}

/// <summary>
/// The dot at the bottom right corner of a picture or PDF page: drag it to resize, or click it for set sizes. It sits
/// just outside the right edge, so it covers neither the picture nor a drawing area's buttons, and stays visible
/// because a finger has no hover to reveal it. The pen never reaches this button: the editor routes pen presses on it
/// by hand (see PageEditor.PictureHandleAt).
/// </summary>
public sealed class PictureHandle : Button
{
    public const double Size = 28;
    /// <summary>How far the target reaches past the picture's right edge.</summary>
    public const double Outside = 22;
    private const double DragThreshold = 4;

    private readonly IBlockHost _host;
    private readonly IPictureView _view;
    private uint? _pointerId;
    private Windows.Foundation.Point _pressedAt;
    private bool _dragging;
    private long _dragEndedAt;

    public PictureHandle(IPictureView view, IBlockHost host)
    {
        _view = view;
        _host = host;
        Content = new Border
        {
            Width = 14, Height = 14, CornerRadius = new CornerRadius(7),
            Background = Palette.Get("AccentFillColorDefaultBrush"),
            BorderBrush = Palette.Solid(0xFFFFFFFF), BorderThickness = new Thickness(2),
        };
        Width = Size; Height = Size; Padding = new Thickness(0);
        MinWidth = 0; MinHeight = 0;
        CornerRadius = new CornerRadius(Size / 2);
        Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        BorderThickness = new Thickness(0);
        ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.SizeNorthwestSoutheast);
        // A finger resizes the picture instead of panning the page.
        ManipulationMode = ManipulationModes.TranslateX | ManipulationModes.TranslateY;
        ToolTipService.SetToolTip(this, "Drag to resize · Click for sizes");
        AutomationProperties.SetName(this, "Resize picture");
        AutomationProperties.SetAutomationId(this, "PictureHandle");

        Click += (_, _) =>
        {
            // The button raises Click on the release that ends a drag.
            if (_dragging || Environment.TickCount64 - _dragEndedAt < 400) return;
            _host.ShowPictureSizes(_view);
        };

        // The button marks its own pointer events handled, so listen to handled ones too.
        AddHandler(PointerPressedEvent, new PointerEventHandler(OnPressed), true);
        AddHandler(PointerMovedEvent, new PointerEventHandler(OnMoved), true);
        AddHandler(PointerReleasedEvent, new PointerEventHandler(OnReleased), true);
        AddHandler(PointerCanceledEvent, new PointerEventHandler((_, e) => Cancel(e)), true);
        AddHandler(PointerCaptureLostEvent, new PointerEventHandler((_, e) => Cancel(e)), true);
    }

    private void OnPressed(object sender, PointerRoutedEventArgs e)
    {
        if (e.Pointer.PointerDeviceType == PointerDeviceType.Pen) return; // the pen goes through the input layer
        if (e.Pointer.PointerDeviceType == PointerDeviceType.Mouse && !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        _pointerId = e.Pointer.PointerId;
        _pressedAt = e.GetCurrentPoint(null).Position;
        _dragging = false;
        CapturePointer(e.Pointer);
    }

    private void OnMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_pointerId != e.Pointer.PointerId) return;
        if (!_dragging)
        {
            var p = e.GetCurrentPoint(null).Position;
            if (Math.Abs(p.X - _pressedAt.X) < DragThreshold && Math.Abs(p.Y - _pressedAt.Y) < DragThreshold) return;
            _dragging = _host.BeginPictureResize(_view, e);
            if (!_dragging) return;
        }
        _host.ContinuePictureResize(e);
        e.Handled = true;
    }

    private void OnReleased(object sender, PointerRoutedEventArgs e)
    {
        if (_pointerId != e.Pointer.PointerId) return;
        if (Finish()) e.Handled = true; // a plain click leaves the menu to the Click handler
        ReleasePointerCapture(e.Pointer);
    }

    private void Cancel(PointerRoutedEventArgs e)
    {
        if (_pointerId == e.Pointer.PointerId) Finish();
    }

    private bool Finish()
    {
        _pointerId = null;
        if (!_dragging) return false;
        _dragging = false;
        _dragEndedAt = Environment.TickCount64;
        _host.EndPictureResize();
        return true;
    }
}
