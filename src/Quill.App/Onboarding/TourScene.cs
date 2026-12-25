using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Quill.App.Ink;
using Quill.Core.Ink;
using Windows.Foundation;

namespace Quill.App.Onboarding;

/// <summary>
/// A small looping animation on one of the tour's cards. A scene is drawn from the time alone (<see cref="Draw"/>), so
/// it can stop at any moment: with Windows' animations turned off it shows the moment at <see cref="Rest"/>.
/// </summary>
public class TourScene : Canvas
{
    public const double StageWidth = 328, StageHeight = 168;
    private const string Handwriting = "Ink Free, Segoe Print, Segoe Script";

    /// <summary>Length of one loop, in seconds.</summary>
    public required double Length { get; init; }
    /// <summary>The moment that shows the point best without moving.</summary>
    public required double Rest { get; init; }
    /// <summary>Moves everything to where it is <c>t</c> seconds into the loop.</summary>
    public Action<double> Draw { get; set; } = _ => { };

    public TourScene()
    {
        Width = StageWidth;
        Height = StageHeight;
        IsHitTestVisible = false;
        Clip = new RectangleGeometry { Rect = new Rect(0, 0, StageWidth, StageHeight) };
    }

    /// <param name="seconds">Time since the scene started.</param>
    public void Play(double seconds)
    {
        var t = seconds % Length;
        // Fades out and in again between loops, but not in at the very start: the card does that.
        Opacity = Math.Min(seconds < Length ? 1 : Ramp(t, 0, 0.3), 1 - Ramp(t, Length - 0.35, Length));
        Draw(t);
    }

    public void ShowStill()
    {
        Opacity = 1;
        Draw(Rest);
    }

    // ------------------------------------------------------------------ time

    /// <summary>0 before <paramref name="from"/>, 1 after <paramref name="to"/>, even in between.</summary>
    public static double Ramp(double t, double from, double to) => Math.Clamp((t - from) / (to - from), 0, 1);

    /// <summary>Like <see cref="Ramp"/>, but starts and stops gently.</summary>
    public static double Glide(double t, double from, double to)
    {
        var p = Ramp(t, from, to);
        return p * p * (3 - 2 * p);
    }

    /// <summary>1 between the two moments, with a short fade at both ends.</summary>
    public static double During(double t, double from, double to, double fade = 0.2) =>
        Math.Min(Ramp(t, from, from + fade), 1 - Ramp(t, to - fade, to));

    public static double Mix(double a, double b, double p) => a + (b - a) * p;

    // ------------------------------------------------------------------ parts

    public T Put<T>(T element, double x, double y, double opacity = 1) where T : UIElement
    {
        SetLeft(element, x);
        SetTop(element, y);
        element.Opacity = opacity;
        Children.Add(element);
        return element;
    }

    /// <summary>Moves an element away from where it was put.</summary>
    public static void Shift(UIElement element, double dx, double dy)
    {
        if (element.RenderTransform is not TranslateTransform move) element.RenderTransform = move = new TranslateTransform();
        move.X = dx;
        move.Y = dy;
    }

    public static Border Box(double width, double height, string fill, double radius = 8, string? stroke = "CardStrokeColorDefaultBrush") => new()
    {
        Width = width, Height = height, CornerRadius = new CornerRadius(radius), Background = Palette.Get(fill),
        BorderBrush = stroke is null ? null : Palette.Get(stroke), BorderThickness = new Thickness(stroke is null ? 0 : 1),
    };

    public static TextBlock Text(string text, double size, bool bold = false, string color = "TextFillColorPrimaryBrush") => new()
    {
        Text = text, FontSize = size, Foreground = Palette.Get(color), TextWrapping = TextWrapping.NoWrap,
        FontWeight = bold ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
        IsTextScaleFactorEnabled = false, // a picture, not text to read: it has to fit
    };

    public static Icon Glyph(string path, double size, string color = "TextFillColorPrimaryBrush") => new(path, size) { Tint = Palette.Get(color) };

    /// <summary>A grey bar standing in for a line of text.</summary>
    public static Border Line(double width, double height = 5) => Box(width, height, "TourLine", height / 2, null);

    /// <summary>How wide a text is before it's in the window.</summary>
    public static double WidthOf(TextBlock text)
    {
        text.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return text.DesiredSize.Width;
    }

    /// <summary>Text typed letter by letter, with a caret while it's being typed.</summary>
    public sealed class Typed
    {
        private readonly TextBlock _text;
        private readonly Border _caret;
        private readonly string _full;
        private readonly double[] _widths;
        private int _shown = -1;

        public Typed(TourScene scene, TextBlock text, double x, double y)
        {
            _text = text;
            _full = text.Text;
            _widths = new double[_full.Length + 1];
            for (var i = 0; i <= _full.Length; i++)
            {
                text.Text = _full[..i].Replace(' ', '\u00A0'); // a space at the end would measure as nothing
                _widths[i] = i == 0 ? 0 : WidthOf(text);
            }
            scene.Put(text, x, y);
            _caret = scene.Put(Box(1.5, text.FontSize * 1.25, "AccentFillColorDefaultBrush", 0, null), x + 1, y + 1);
        }

        public void At(double t, double from, double to, double caretUntil)
        {
            var n = (int)Math.Round(Ramp(t, from, to) * _full.Length);
            if (n != _shown) _text.Text = _full[..n];
            _shown = n;
            Shift(_caret, _widths[n], 0);
            _caret.Opacity = t >= from - 0.3 && t < caretUntil && (t < to || (t - to) % 0.9 < 0.5) ? 1 : 0;
        }

        public double Opacity { set => _text.Opacity = value; }
    }

    /// <summary>Handwriting that appears from left to right under the pen.</summary>
    public sealed class Written
    {
        private readonly RectangleGeometry _clip = new();
        private readonly double _x, _y, _width, _height;
        public TextBlock Element { get; }

        public Written(TourScene scene, string text, double size, double x, double y)
        {
            Element = Text(text, size, color: "TourInk");
            Element.FontFamily = new FontFamily(Handwriting);
            Element.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
            _width = WidthOf(Element);
            _height = Element.DesiredSize.Height;
            _x = x;
            _y = y;
            Element.Clip = _clip;
            scene.Put(Element, x, y);
        }

        public double Width => _width;
        public double Height => _height;

        /// <summary>Shows this much of it (0 to 1).</summary>
        public void Reveal(double p) => _clip.Rect = new Rect(0, 0, p <= 0 ? 0 : _width * p + 2, _height);

        /// <summary>Where the pen's tip is then, going up and down as it writes.</summary>
        public Point Tip(double p) => new(_x + _width * p, _y + _height * (0.56 + 0.17 * Math.Sin(p * _width * 0.55)));
    }

    /// <summary>A pen stroke along some points, drawn from its start.</summary>
    public sealed class Stroke
    {
        private readonly Point[] _points;
        private readonly Polyline _line;
        private int _shown;

        public Stroke(TourScene scene, IEnumerable<Point> points, double thickness = 2.2, string color = "TourInk", bool dashed = false)
        {
            _points = points.ToArray();
            _line = new Polyline
            {
                Stroke = Palette.Get(color), StrokeThickness = thickness, StrokeLineJoin = PenLineJoin.Round,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            };
            if (dashed) _line.StrokeDashArray = new DoubleCollection { 3, 2.5 };
            scene.Put(_line, 0, 0);
        }

        public Polyline Element => _line;

        public void Reveal(double p)
        {
            var n = p <= 0 ? 0 : Math.Max(2, (int)Math.Round(p * _points.Length));
            if (n < _shown) { _line.Points.Clear(); _shown = 0; }
            for (; _shown < n; _shown++) _line.Points.Add(_points[_shown]);
        }

        public Point Tip(double p) => _points[Math.Clamp((int)Math.Round(p * _points.Length) - 1, 0, _points.Length - 1)];
    }

    /// <summary>A hand-drawn ring: a little uneven, and its end overshoots its start.</summary>
    public static IEnumerable<Point> Ring(double cx, double cy, double rx, double ry)
    {
        const int steps = 60;
        for (var i = 0; i <= steps; i++)
        {
            var a = -2.2 + i / (double)steps * (Math.PI * 2 + 0.35);
            var wobble = 1 + 0.05 * Math.Sin(a * 2 + 1) - 0.05 * i / steps;
            yield return new Point(cx + Math.Cos(a) * rx * wobble, cy + Math.Sin(a) * ry * wobble);
        }
    }

    /// <summary>A hand-drawn, nearly straight line.</summary>
    public static IEnumerable<Point> Underline(double x, double y, double width)
    {
        const int steps = 30;
        for (var i = 0; i <= steps; i++) yield return new Point(x + width * i / steps, y + Math.Sin(i * 0.35) * 0.9);
    }

    /// <summary>The pen. Its tip is at the point it's moved to.</summary>
    public sealed class Pen
    {
        private const double Size = 26;
        private readonly Icon _icon;

        public Pen(TourScene scene)
        {
            _icon = Glyph(IconPaths.Pencil, Size);
            scene.Put(_icon, -Size * 2 / 24, -Size * 22 / 24); // the icon's tip is at (2, 22) of 24
        }

        public void At(Point tip, double opacity)
        {
            Shift(_icon, tip.X, tip.Y);
            _icon.Opacity = opacity;
        }

        /// <summary>
        /// Comes in from the lower right, follows <paramref name="path"/> between the two moments, and leaves again.
        /// </summary>
        public void Follow(double t, double from, double to, Func<double, Point> path)
        {
            const double travel = 0.45;
            var away = 1 - Motion.EaseOutCubic(Ramp(t, from - travel, from)) + Glide(t, to + 0.1, to + 0.1 + travel);
            var at = path(Ramp(t, from, to));
            At(new Point(at.X + 26 * away, at.Y + 22 * away), 1 - Math.Clamp(away, 0, 1));
        }

        /// <summary>The same with two strokes: it lifts a little on its way from the first to the second.</summary>
        public void Follow(double t, (double From, double To, Func<double, Point> Path) first, (double From, double To, Func<double, Point> Path) second)
        {
            if (t < first.To) Follow(t, first.From, first.To, first.Path);
            else if (t >= second.From) Follow(Math.Max(t, second.From), second.From, second.To, second.Path);
            else
            {
                Point a = first.Path(1), b = second.Path(0);
                var p = Glide(t, first.To, second.From);
                At(new Point(Mix(a.X, b.X, p), Mix(a.Y, b.Y, p) - 6 * Math.Sin(p * Math.PI)), 1);
            }
        }
    }

    /// <summary>A fingertip or mouse pointer: a soft dot that shrinks as it presses.</summary>
    public sealed class Pointer
    {
        private readonly Ellipse _dot;
        private const double Size = 24;

        public Pointer(TourScene scene)
        {
            _dot = new Ellipse { Width = Size, Height = Size, Fill = Palette.Get("TourPointer"), Stroke = Palette.Get("AccentFillColorDefaultBrush"), StrokeThickness = 1.5 };
            _dot.RenderTransform = new CompositeTransform { CenterX = Size / 2, CenterY = Size / 2 };
            scene.Put(_dot, -Size / 2, -Size / 2);
        }

        /// <param name="press">0 hovering, 1 pressed down.</param>
        public void At(double x, double y, double opacity, double press = 0)
        {
            var place = (CompositeTransform)_dot.RenderTransform;
            place.TranslateX = x;
            place.TranslateY = y;
            place.ScaleX = place.ScaleY = 1 - 0.35 * press;
            _dot.Opacity = opacity;
        }

        /// <summary>Comes up to a point, taps it at the given moment and leaves.</summary>
        public void Tap(double t, double at, double x, double y) =>
            At(x + 14 * (1 - Glide(t, at - 0.6, at - 0.1)), y + 14 * (1 - Glide(t, at - 0.6, at - 0.1)),
                During(t, at - 0.6, at + 0.5), Pressed(t, at));

        public static double Pressed(double t, double at) => During(t, at - 0.1, at + 0.2, 0.1);
    }
}
