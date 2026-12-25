using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Quill.App.Ink;

namespace Quill.App.Editor;

/// <summary>
/// The round button at the bottom right corner of a PDF page while it's being resized: drag it. The pen never reaches
/// it: the editor routes pen presses on it by hand, as for the other buttons on the page (see PageEditor.BeginInput).
/// </summary>
public sealed class PageSizeHandle : Button
{
    public const double Size = 40;

    private readonly IBlockHost _host;
    private uint? _pointerId;

    public PageSizeHandle(IBlockHost host)
    {
        _host = host;
        Content = new Icon(IconPaths.ResizeCorner, 18) { Tint = Palette.Solid(0xFFFFFFFF) };
        Width = Size; Height = Size; Padding = new Thickness(0);
        CornerRadius = new CornerRadius(Size / 2);
        BorderThickness = new Thickness(0);
        // Always the same strong blue: it sits on white paper in dark mode too.
        foreach (var key in new[] { "ButtonBackground", "ButtonBackgroundPointerOver", "ButtonBackgroundPressed" })
            Resources[key] = Palette.Solid(0xFF005FB8);
        ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.SizeNorthwestSoutheast);
        // A finger resizes the page instead of panning.
        ManipulationMode = ManipulationModes.TranslateX | ManipulationModes.TranslateY;
        ToolTipService.SetToolTip(this, "Drag to resize");
        AutomationProperties.SetName(this, "Drag to resize the PDF page");
        AutomationProperties.SetAutomationId(this, "PageSizeHandle");

        // The button marks its own pointer events handled, so listen to handled ones too.
        AddHandler(PointerPressedEvent, new PointerEventHandler(OnPressed), true);
        AddHandler(PointerMovedEvent, new PointerEventHandler(OnMoved), true);
        AddHandler(PointerReleasedEvent, new PointerEventHandler(OnReleased), true);
        AddHandler(PointerCanceledEvent, new PointerEventHandler((_, e) => Finish(e)), true);
        AddHandler(PointerCaptureLostEvent, new PointerEventHandler((_, e) => Finish(e)), true);
    }

    private void OnPressed(object sender, PointerRoutedEventArgs e)
    {
        if (e.Pointer.PointerDeviceType == PointerDeviceType.Pen) return; // the pen goes through the input layer
        if (e.Pointer.PointerDeviceType == PointerDeviceType.Mouse && !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        _pointerId = e.Pointer.PointerId;
        CapturePointer(e.Pointer);
        _host.BeginPageSizeDrag(e);
    }

    private void OnMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_pointerId != e.Pointer.PointerId) return;
        _host.ContinuePageSizeDrag(e);
        e.Handled = true;
    }

    private void OnReleased(object sender, PointerRoutedEventArgs e)
    {
        if (_pointerId != e.Pointer.PointerId) return;
        Finish(e);
        ReleasePointerCapture(e.Pointer);
    }

    private void Finish(PointerRoutedEventArgs e)
    {
        if (_pointerId != e.Pointer.PointerId) return;
        _pointerId = null;
        _host.EndPageSizeDrag();
    }
}
