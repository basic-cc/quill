using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace Quill.App.Ink;

/// <summary>Outline icon paths used by the ink toolbar (24x24 viewBox, drawn with a 2px round stroke).</summary>
public static class IconPaths
{
    // Generated from lucide-static (ISC licence, see THIRD-PARTY-NOTICES.md). 24x24 viewBox, stroke width 2.
    public const string Undo = "M 9 14 L 4 9 l 5 -5 M 4 9 h 10.5 a 5.5 5.5 0 0 1 5.5 5.5 a 5.5 5.5 0 0 1 -5.5 5.5 H 11";
    public const string Redo = "M 15 14 l 5 -5 l -5 -5 M 20 9 H 9.5 A 5.5 5.5 0 0 0 4 14.5 A 5.5 5.5 0 0 0 9.5 20 H 13";
    public const string Plus = "M 5 12 h 14 M 12 5 v 14";
    public const string Pen = "M 13 21 h 8 M 21.174 6.812 a 1 1 0 0 0 -3.986 -3.987 L 3.842 16.174 a 2 2 0 0 0 -0.5 0.83 l -1.321 4.352 a 0.5 0.5 0 0 0 0.623 0.622 l 4.353 -1.32 a 2 2 0 0 0 0.83 -0.497 z";
    public const string Highlighter = "M 9 11 l -6 6 v 3 h 9 l 3 -3 M 22 12 l -4.6 4.6 a 2 2 0 0 1 -2.8 0 l -5.2 -5.2 a 2 2 0 0 1 0 -2.8 L 14 4";
    public const string Eraser = "M 21 21 H 8 a 2 2 0 0 1 -1.42 -0.587 l -3.994 -3.999 a 2 2 0 0 1 0 -2.828 l 10 -10 a 2 2 0 0 1 2.829 0 l 5.999 6 a 2 2 0 0 1 0 2.828 L 12.834 21 M 5.082 11.09 l 8.828 8.828";
    public const string Square = "M 5 3 H 19 A 2.0 2.0 0 0 1 21 5 V 19 A 2.0 2.0 0 0 1 19 21 H 5 A 2.0 2.0 0 0 1 3 19 V 5 A 2.0 2.0 0 0 1 5 3 Z";
    public const string Circle = "M 2 12 A 10 10 0 1 0 22 12 A 10 10 0 1 0 2 12 Z";
    public const string Triangle = "M 13.73 4 a 2 2 0 0 0 -3.46 0 l -8 14 A 2 2 0 0 0 4 21 h 16 a 2 2 0 0 0 1.73 -3 Z";
    public const string Arrow = "M 13 5 h 6 v 6 M 19 5 L 5 19";
    public const string Lasso = "M 3.704 14.467 a 10 8 0 1 1 3.115 2.375 M 7 22 a 5 5 0 0 1 -2 -3.994 M 3 16 A 2 2 0 1 0 7 16 A 2 2 0 1 0 3 16 Z";
    public const string RectSelect = "M 5 3 a 2 2 0 0 0 -2 2 M 19 3 a 2 2 0 0 1 2 2 M 21 19 a 2 2 0 0 1 -2 2 M 5 21 a 2 2 0 0 1 -2 -2 M 9 3 h 1 M 9 21 h 1 M 14 3 h 1 M 14 21 h 1 M 3 9 v 1 M 21 9 v 1 M 3 14 v 1 M 21 14 v 1";
    public const string Hand = "M 18 11 V 6 a 2 2 0 0 0 -2 -2 a 2 2 0 0 0 -2 2 M 14 10 V 4 a 2 2 0 0 0 -2 -2 a 2 2 0 0 0 -2 2 v 2 M 10 10.5 V 6 a 2 2 0 0 0 -2 -2 a 2 2 0 0 0 -2 2 v 8 M 18 8 a 2 2 0 1 1 4 0 v 6 a 8 8 0 0 1 -8 8 h -2 c -2.8 0 -4.5 -0.86 -5.99 -2.34 l -3.6 -3.6 a 2 2 0 0 1 2.83 -2.82 L 7 15";
    public const string More = "M 11 12 A 1 1 0 1 0 13 12 A 1 1 0 1 0 11 12 Z M 18 12 A 1 1 0 1 0 20 12 A 1 1 0 1 0 18 12 Z M 4 12 A 1 1 0 1 0 6 12 A 1 1 0 1 0 4 12 Z";
    public const string Trash = "M 10 11 v 6 M 14 11 v 6 M 19 6 v 14 a 2 2 0 0 1 -2 2 H 7 a 2 2 0 0 1 -2 -2 V 6 M 3 6 h 18 M 8 6 V 4 a 2 2 0 0 1 2 -2 h 4 a 2 2 0 0 1 2 2 v 2";
    public const string Trim = "M 10 12 H 8 M 12 22 v -6 M 12 8 V 2 M 15 19 l -3 -3 l -3 3 M 15 5 l -3 3 l -3 -3 M 16 12 h -2 M 22 12 h -2 M 4 12 H 2";
    public const string Palette = "M 12 22 a 1 1 0 0 1 0 -20 a 10 9 0 0 1 10 9 a 5 5 0 0 1 -5 5 h -2.25 a 1.75 1.75 0 0 0 -1.4 2.8 l 0.3 0.4 a 1.75 1.75 0 0 1 -1.4 2.8 z M 13 6.5 A 0.5 0.5 0 1 0 14 6.5 A 0.5 0.5 0 1 0 13 6.5 Z M 17 10.5 A 0.5 0.5 0 1 0 18 10.5 A 0.5 0.5 0 1 0 17 10.5 Z M 6 12.5 A 0.5 0.5 0 1 0 7 12.5 A 0.5 0.5 0 1 0 6 12.5 Z M 8 7.5 A 0.5 0.5 0 1 0 9 7.5 A 0.5 0.5 0 1 0 8 7.5 Z";
    public const string Divider = "M 16 16 l -4 4 l -4 -4 M 3 12 h 18 M 8 8 l 4 -4 l 4 4";
    public const string DrawingArea = "M 12 3 H 5 a 2 2 0 0 0 -2 2 v 14 a 2 2 0 0 0 2 2 h 14 a 2 2 0 0 0 2 -2 v -7 M 18.375 2.625 a 1 1 0 0 1 3 3 l -9.013 9.014 a 2 2 0 0 1 -0.853 0.505 l -2.873 0.84 a 0.5 0.5 0 0 1 -0.62 -0.62 l 0.84 -2.873 a 2 2 0 0 1 0.506 -0.852 z";
    public const string FileText = "M 6 22 a 2 2 0 0 1 -2 -2 V 4 a 2 2 0 0 1 2 -2 h 8 a 2.4 2.4 0 0 1 1.704 0.706 l 3.588 3.588 A 2.4 2.4 0 0 1 20 8 v 12 a 2 2 0 0 1 -2 2 z M 14 2 v 5 a 1 1 0 0 0 1 1 h 5 M 10 9 H 8 M 16 13 H 8 M 16 17 H 8";
    public const string FilePdf = "M 14 2 v 5 a 1 1 0 0 0 1 1 h 5 M 4 11 V 4 a 2 2 0 0 1 2 -2 h 8 a 2.4 2.4 0 0 1 1.706 0.706 l 3.588 3.588 A 2.4 2.4 0 0 1 20 8 v 12 a 2 2 0 0 1 -2 2 H 6 a 2 2 0 0 1 -2 -2 v -1 M 4 15 h 8 M 9 18 l 3 -3 l -3 -3";
    public const string Pipette = "M 12 9 l -8.414 8.414 A 2 2 0 0 0 3 18.828 v 1.344 a 2 2 0 0 1 -0.586 1.414 A 2 2 0 0 1 3.828 21 h 1.344 a 2 2 0 0 0 1.414 -0.586 L 15 12 M 18 9 l 0.4 0.4 a 1 1 0 1 1 -3 3 l -3.8 -3.8 a 1 1 0 1 1 3 -3 l 0.4 0.4 l 3.4 -3.4 a 1 1 0 1 1 3 3 z M 2 22 l 0.414 -0.414";
    public const string Copy = "M 10 8 H 20 A 2.0 2.0 0 0 1 22 10 V 20 A 2.0 2.0 0 0 1 20 22 H 10 A 2.0 2.0 0 0 1 8 20 V 10 A 2.0 2.0 0 0 1 10 8 Z M 4 16 c -1.1 0 -2 -0.9 -2 -2 V 4 c 0 -1.1 0.9 -2 2 -2 h 10 c 1.1 0 2 0.9 2 2";
    public const string Scissors = "M 3 6 A 3 3 0 1 0 9 6 A 3 3 0 1 0 3 6 Z M 8.12 8.12 L 12 12 M 20 4 L 8.12 15.88 M 3 18 A 3 3 0 1 0 9 18 A 3 3 0 1 0 3 18 Z M 14.8 14.8 L 20 20";
    // Pen over a letter A: the lucide square-pen pencil (scaled 0.85 toward the top-right corner) resting on an "A".
    public const string WriteOverText = "M 2 22 L 7.5 8 L 13 22 M 4.2 17 h 6.6 M 18.919 2.531 a 0.85 0.85 0 0 1 2.55 2.55 l -7.661 7.662 a 1.7 1.7 0 0 1 -0.725 0.429 l -2.442 0.714 a 0.425 0.425 0 0 1 -0.527 -0.527 l 0.714 -2.442 a 1.7 1.7 0 0 1 0.43 -0.724 z";
    public const string Pencil = "M 21.174 6.812 a 1 1 0 0 0 -3.986 -3.987 L 3.842 16.174 a 2 2 0 0 0 -0.5 0.83 l -1.321 4.352 a 0.5 0.5 0 0 0 0.623 0.622 l 4.353 -1.32 a 2 2 0 0 0 0.83 -0.497 z M 15 5 l 4 4";
    public const string Fountain = "M 15.707 21.293 a 1 1 0 0 1 -1.414 0 l -1.586 -1.586 a 1 1 0 0 1 0 -1.414 l 5.586 -5.586 a 1 1 0 0 1 1.414 0 l 1.586 1.586 a 1 1 0 0 1 0 1.414 z M 18 13 l -1.375 -6.874 a 1 1 0 0 0 -0.746 -0.776 L 3.235 2.028 a 1 1 0 0 0 -1.207 1.207 L 5.35 15.879 a 1 1 0 0 0 0.776 0.746 L 13 18 M 2.3 2.3 l 7.286 7.286 M 9 11 a 2 2 0 1 0 4 0 a 2 2 0 1 0 -4 0";
    public const string Keyboard = "M 4 5 H 20 A 2 2 0 0 1 22 7 V 17 A 2 2 0 0 1 20 19 H 4 A 2 2 0 0 1 2 17 V 7 A 2 2 0 0 1 4 5 Z M 6 9 h 0.01 M 10 9 h 0.01 M 14 9 h 0.01 M 18 9 h 0.01 M 6 13 h 0.01 M 18 13 h 0.01 M 10 13 h 4 M 8 16 h 8";
    public const string Type = "M 12 4 v 16 M 4 7 V 5 a 1 1 0 0 1 1 -1 h 14 a 1 1 0 0 1 1 1 v 2 M 9 20 h 6";
    public const string ResizeCorner = "M 21 14 v 7 h -7 M 21 21 L 14 14 M 3 10 V 3 h 7 M 3 3 L 10 10";
    public const string Scaling = "M 12 3 H 5 a 2 2 0 0 0 -2 2 v 14 a 2 2 0 0 0 2 2 h 14 a 2 2 0 0 0 2 -2 v -7 M 14 15 H 9 v -5 M 16 3 h 5 v 5 M 21 3 L 9 15";
    public const string ChevronUp = "M 18 15 l -6 -6 l -6 6";
    public const string Line = "M 5 19 L 19 5";
    public const string Close = "M 18 6 L 6 18 M 6 6 l 12 12";
    public const string Check = "M 20 6 L 9 17 l -5 -5";
    public const string ImageDown = "M 10.3 21 H 5 a 2 2 0 0 1 -2 -2 V 5 a 2 2 0 0 1 2 -2 h 14 a 2 2 0 0 1 2 2 v 10 l -3.1 -3.1 a 2 2 0 0 0 -2.814 0.014 L 6 21 M 14 19 l 3 3 v -5.5 M 17 22 l 3 -3 M 7 9 A 2 2 0 1 0 11 9 A 2 2 0 1 0 7 9 Z";
    public const string ArrowUpToLine = "M 5 3 h 14 M 18 13 l -6 -6 l -6 6 M 12 7 v 14";
    public const string Image = "M 5 3 H 19 A 2.0 2.0 0 0 1 21 5 V 19 A 2.0 2.0 0 0 1 19 21 H 5 A 2.0 2.0 0 0 1 3 19 V 5 A 2.0 2.0 0 0 1 5 3 Z M 7 9 A 2 2 0 1 0 11 9 A 2 2 0 1 0 7 9 Z M 21 15 l -3.086 -3.086 a 2 2 0 0 0 -2.828 0 L 6 21";
    public const string SquareMousePointer = "M 12.034 12.681 a 0.498 0.498 0 0 1 0.647 -0.647 l 9 3.5 a 0.5 0.5 0 0 1 -0.033 0.943 l -3.444 1.068 a 1 1 0 0 0 -0.66 0.66 l -1.067 3.443 a 0.5 0.5 0 0 1 -0.943 0.033 z M 21 11 V 5 a 2 2 0 0 0 -2 -2 H 5 a 2 2 0 0 0 -2 2 v 14 a 2 2 0 0 0 2 2 h 6";

    // Formatting bar (lucide-static 1.88.0).
    public const string Bold = "M 6 12 h 9 a 4 4 0 0 1 0 8 H 7 a 1 1 0 0 1 -1 -1 V 5 a 1 1 0 0 1 1 -1 h 7 a 4 4 0 0 1 0 8";
    public const string Italic = "M 19 4 L 10 4 M 14 20 L 5 20 M 15 4 L 9 20";
    public const string Underline = "M 6 4 v 6 a 6 6 0 0 0 12 0 V 4 M 4 20 L 20 20";
    public const string TextColor = "M 4 20 h 16 M 6 16 l 6 -12 l 6 12 M 8 12 h 8";
    public const string Link = "M 11 6 l 1.5 -1.5 a 5 5 0 0 1 8.415 3.51 A 5 5 0 0 1 19.5 11.5 L 18 13 M 13 18 l -1.5 1.5 a 5 5 0 0 1 -8.415 -3.51 A 5 5 0 0 1 4.5 12.5 L 6 11 M 9 15 l 6 -6";
    public const string Picture = "M 5 3 H 19 A 2 2 0 0 1 21 5 V 19 A 2 2 0 0 1 19 21 H 5 A 2 2 0 0 1 3 19 V 5 A 2 2 0 0 1 5 3 Z M 7 9 A 2 2 0 1 0 11 9 A 2 2 0 1 0 7 9 Z M 21 15 l -3.086 -3.086 a 2 2 0 0 0 -2.828 0 L 6 21";
    public const string AlignLeft = "M 21 5 H 3 M 15 12 H 3 M 17 19 H 3";
    public const string AlignCenter = "M 21 5 H 3 M 17 12 H 7 M 19 19 H 5";
    public const string AlignRight = "M 21 5 H 3 M 21 12 H 9 M 21 19 H 7";
    public const string AlignJustify = "M 3 5 h 18 M 3 12 h 18 M 3 19 h 18";
    public const string LineSpacing = "M 3 5 h 8 M 3 12 h 8 M 3 19 h 8 M 15 8 l 3 -3 l 3 3 M 15 16 l 3 3 l 3 -3";
    public const string ListChecks = "M 13 5 h 8 M 13 12 h 8 M 13 19 h 8 M 3 17 l 2 2 l 4 -4 M 3 7 l 2 2 l 4 -4";
    public const string ListBullets = "M 3 5 h .01 M 3 12 h .01 M 3 19 h .01 M 8 5 h 13 M 8 12 h 13 M 8 19 h 13";
    public const string ListOrdered = "M 11 5 h 10 M 11 12 h 10 M 11 19 h 10 M 4 4 h 1 v 5 M 4 9 h 2 M 6.5 20 H 3.4 c 0 -1 2.6 -1.925 2.6 -3.5 a 1.5 1.5 0 0 0 -2.6 -1.02";
    public const string IndentDecrease = "M 21 5 H 11 M 21 12 H 11 M 21 19 H 11 M 7 8 l -4 4 l 4 4";
    public const string IndentIncrease = "M 21 5 H 11 M 21 12 H 11 M 21 19 H 11 M 3 8 l 4 4 l -4 4";
    public const string ClearFormatting = "M 4 7 V 4 h 16 v 3 M 5 20 h 6 M 13 4 L 8 20 M 15 15 l 5 5 M 20 15 l -5 5";
    public const string Minus = "M 5 12 h 14";
    public const string ChevronDown = "M 6 9 l 6 6 l 6 -6";
    public const string ExternalLink = "M 15 3 h 6 v 6 M 10 14 L 21 3 M 18 13 v 6 a 2 2 0 0 1 -2 2 H 5 a 2 2 0 0 1 -2 -2 V 8 a 2 2 0 0 1 2 -2 h 6";
    public const string Unlink = "M 11 6 l 1.5 -1.5 a 5 5 0 0 1 8.415 3.51 A 5 5 0 0 1 19.5 11.5 L 18 13 M 13 18 l -1.5 1.5 a 5 5 0 0 1 -8.415 -3.51 A 5 5 0 0 1 4.5 12.5 L 6 11 M 17 20 v 2 M 2 7 h 2 M 20 17 h 2 M 7 2 v 2";
}

/// <summary>
/// A stroked outline icon. Its colour follows the inherited Foreground (so it dims when its button is disabled
/// and follows the theme), unless <see cref="Tint"/> is set.
/// </summary>
public sealed class Icon : UserControl
{
    private readonly Microsoft.UI.Xaml.Shapes.Path _path;
    private Brush? _tint;

    public Icon(string data, double size = 20)
    {
        Width = size;
        Height = size;
        IsTabStop = false;
        _path = new Microsoft.UI.Xaml.Shapes.Path
        {
            StrokeThickness = 2,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            Width = 24,
            Height = 24,
        };
        SetData(data);
        Content = new Viewbox { Child = new Canvas { Width = 24, Height = 24, Children = { _path } }, Stretch = Stretch.Uniform };
        RegisterPropertyChangedCallback(ForegroundProperty, (_, _) => UpdateStroke());
        Loaded += (_, _) => { HookColourSource(); UpdateStroke(); };
        Unloaded += (_, _) => UnhookColourSource();
        ActualThemeChanged += (_, _) => UpdateStroke();
        // The button's visual state (enabled, hover, pressed) settles just after IsEnabled flips.
        IsEnabledChanged += (_, _) => DispatcherQueue?.TryEnqueue(UpdateStroke);
        UpdateStroke();
    }

    // The icon takes its colour from the nearest ContentPresenter (a button's content) or control above it, watched
    // directly. Relying on the inherited Foreground alone left icons stuck on the colour they had when first shown:
    // after switching to light mode the formatting bar kept white icons on a light grey bar, and buttons enabled
    // later kept their faded "disabled" grey.
    private DependencyObject? _colourSource;
    private long _colourToken;

    private void HookColourSource()
    {
        var p = VisualTreeHelper.GetParent(this);
        while (p is not null and not ContentPresenter and not Control) p = VisualTreeHelper.GetParent(p);
        if (ReferenceEquals(p, _colourSource)) return;
        UnhookColourSource();
        _colourSource = p;
        if (p is ContentPresenter cp) _colourToken = cp.RegisterPropertyChangedCallback(ContentPresenter.ForegroundProperty, (_, _) => UpdateStroke());
        else if (p is Control c) _colourToken = c.RegisterPropertyChangedCallback(Control.ForegroundProperty, (_, _) => UpdateStroke());
    }

    private void UnhookColourSource()
    {
        if (_colourSource is ContentPresenter cp) cp.UnregisterPropertyChangedCallback(ContentPresenter.ForegroundProperty, _colourToken);
        else if (_colourSource is Control c) c.UnregisterPropertyChangedCallback(Control.ForegroundProperty, _colourToken);
        _colourSource = null;
    }

    private Brush? SourceForeground => _colourSource switch
    {
        ContentPresenter cp => cp.Foreground,
        Control c => c.Foreground,
        _ => null,
    };

    public void SetData(string data) => _path.Data = Parse(data);

    /// <summary>
    /// Builds the geometry from SVG-style path data (the subset used in <see cref="IconPaths"/>: M L H V C A Z,
    /// absolute or relative, every argument separated by spaces).
    /// </summary>
    private static PathGeometry Parse(string data)
    {
        var geo = new PathGeometry();
        var t = data.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        int i = 0;
        double x = 0, y = 0, sx = 0, sy = 0;
        PathFigure? fig = null;
        double N() => double.Parse(t[i++], System.Globalization.CultureInfo.InvariantCulture);
        Windows.Foundation.Point P(double px, double py) => new(px, py);
        while (i < t.Length)
        {
            var cmd = t[i++][0];
            var rel = char.IsLower(cmd);
            double bx = rel ? x : 0, by = rel ? y : 0;
            switch (char.ToUpperInvariant(cmd))
            {
                case 'M':
                    x = bx + N(); y = by + N();
                    sx = x; sy = y;
                    fig = new PathFigure { StartPoint = P(x, y), IsClosed = false, IsFilled = false };
                    geo.Figures.Add(fig);
                    break;
                case 'L':
                    x = bx + N(); y = by + N();
                    fig?.Segments.Add(new LineSegment { Point = P(x, y) });
                    break;
                case 'H':
                    x = bx + N();
                    fig?.Segments.Add(new LineSegment { Point = P(x, y) });
                    break;
                case 'V':
                    y = (rel ? y : 0) + N();
                    fig?.Segments.Add(new LineSegment { Point = P(x, y) });
                    break;
                case 'C':
                    {
                        var c1 = P(bx + N(), by + N());
                        var c2 = P(bx + N(), by + N());
                        x = bx + N(); y = by + N();
                        fig?.Segments.Add(new BezierSegment { Point1 = c1, Point2 = c2, Point3 = P(x, y) });
                        break;
                    }
                case 'A':
                    {
                        double rx = N(), ry = N(), rot = N();
                        var large = t[i++] == "1";
                        var sweep = t[i++] == "1";
                        x = bx + N(); y = by + N();
                        fig?.Segments.Add(new ArcSegment
                        {
                            Size = new Windows.Foundation.Size(rx, ry), RotationAngle = rot, IsLargeArc = large,
                            SweepDirection = sweep ? SweepDirection.Clockwise : SweepDirection.Counterclockwise,
                            Point = P(x, y),
                        });
                        break;
                    }
                case 'Z':
                    if (fig is not null) fig.IsClosed = true;
                    x = sx; y = sy;
                    break;
                default:
                    throw new FormatException("Unsupported path command " + cmd);
            }
        }
        return geo;
    }

    /// <summary>Fixed colour for the icon (null: follow Foreground).</summary>
    public Brush? Tint
    {
        get => _tint;
        set { _tint = value; UpdateStroke(); }
    }

    private void UpdateStroke() => _path.Stroke = _tint ?? SourceForeground ?? Foreground;
}
