using Microsoft.UI.Dispatching;
using Windows.Devices.Input;
using Windows.Foundation.Metadata;

namespace Quill.App.Ink;

/// <summary>
/// The pen's top (tail) button, which Surface pens and other Bluetooth pens report over Bluetooth, so it works at
/// any distance from the screen, unlike the side (barrel) button, which only the digitizer sees while the pen is
/// in range. Windows hands top-button clicks to the foreground app only while "Allow apps to override the shortcut
/// button behavior" is on (Settings &gt; Bluetooth &amp; devices &gt; Pen &amp; Windows Ink); otherwise its own
/// shortcut (screenshot, Whiteboard, …) runs and <see cref="IsSupported"/> is false.
/// </summary>
public sealed class PenTailButton
{
    private readonly DispatcherQueue _dispatcher;
    private readonly PenButtonListener? _listener;

    /// <summary>Raised on the UI thread when the top button is double-clicked.</summary>
    public event Action? DoubleClicked;
    /// <summary>Raised on the UI thread when Windows starts or stops sending top-button presses to apps.</summary>
    public event Action? SupportChanged;

    public PenTailButton(DispatcherQueue dispatcher)
    {
        _dispatcher = dispatcher;
        try
        {
            // Windows 10 2004+; the app's minimum is 1809, so check before touching the type.
            if (!ApiInformation.IsTypePresent("Windows.Devices.Input.PenButtonListener")) return;
            _listener = PenButtonListener.GetDefault();
            _listener.TailButtonDoubleClicked += (_, _) => _dispatcher.TryEnqueue(() => DoubleClicked?.Invoke());
            _listener.IsSupportedChanged += (_, _) => _dispatcher.TryEnqueue(() => SupportChanged?.Invoke());
            App.Log($"Pen top button listener ready (supported: {IsSupported}).");
        }
        catch (Exception ex)
        {
            _listener = null;
            App.Log("Pen top button listener unavailable: " + ex.Message);
        }
    }

    /// <summary>True when this version of Windows has the pen button API at all.</summary>
    public bool IsAvailable => _listener is not null;

    /// <summary>True when Windows will currently pass top-button presses to Quill (a pen is paired and apps may override the button).</summary>
    public bool IsSupported
    {
        get
        {
            try { return _listener is not null && PenButtonListener.IsSupported(); }
            catch { return false; }
        }
    }
}
