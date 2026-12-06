namespace Quill.Core.Text;

/// <summary>Where the text caret is drawn: its top-left corner and height, in the editor's coordinates.</summary>
public readonly record struct CaretBox(double X, double Y, double Height);

/// <summary>
/// Caret geometry and the short glide between caret positions. The text editor reports where the insertion point is;
/// these helpers turn that into a bar that always looks like a bar, and slide it from one place to the next.
/// </summary>
public static class CaretMotion
{
    /// <summary>Glide time when the caret moves along the same line (typing, arrow keys).</summary>
    public const double SameLineMs = 80;

    /// <summary>Glide time when the caret changes line (wrapping, Enter, Up/Down, a click elsewhere).</summary>
    public const double NewLineMs = 130;

    /// <summary>
    /// The editor sometimes reports the insertion point with no height or a tiny one (an empty line, right after a
    /// size or style change, or before the line has been laid out). Drawn as is, the caret shrinks to a dot. This
    /// keeps the bar between 1.1 and 1.5 times the font size: too short and it grows around the reported spot, with no
    /// height it hangs from the reported top, and too tall (extra line spacing) it sits on the line's bottom.
    /// </summary>
    public static CaretBox Normalize(double x, double y, double height, double fontSize)
    {
        if (!double.IsFinite(fontSize) || fontSize <= 0) fontSize = 15;
        if (!double.IsFinite(x)) x = 0;
        if (!double.IsFinite(y)) y = 0;
        var min = fontSize * 1.1;
        var max = fontSize * 1.5;
        if (!double.IsFinite(height) || height <= 0.5) return new CaretBox(x, y, fontSize * 1.33);
        if (height < min) return new CaretBox(x, y + height / 2 - min / 2, min);
        if (height > max) return new CaretBox(x, y + height - max, max);
        return new CaretBox(x, y, height);
    }

    /// <summary>True when two caret positions are on different lines (their vertical spans don't overlap by half).</summary>
    public static bool ChangesLine(CaretBox a, CaretBox b)
    {
        var overlap = Math.Min(a.Y + a.Height, b.Y + b.Height) - Math.Max(a.Y, b.Y);
        return overlap < Math.Min(a.Height, b.Height) / 2;
    }
}

/// <summary>A caret that eases from where it is drawn now to its latest target. Times are in milliseconds.</summary>
public sealed class CaretGlide
{
    private CaretBox _from, _to;
    private double _start, _duration;
    private bool _placed;

    public CaretBox Target => _to;

    /// <summary>Moves the target. With <paramref name="animate"/> off (or for the first position) the caret jumps there.</summary>
    public void MoveTo(CaretBox target, double now, bool animate)
    {
        if (_placed && target == _to) return;
        var current = _placed ? At(now) : target;
        _from = animate && _placed ? current : target;
        _duration = animate && _placed
            ? (CaretMotion.ChangesLine(current, target) ? CaretMotion.NewLineMs : CaretMotion.SameLineMs)
            : 0;
        _to = target;
        _start = now;
        _placed = true;
    }

    /// <summary>Forgets the position, so the next <see cref="MoveTo"/> places the caret without a glide.</summary>
    public void Reset() => _placed = false;

    public bool IsMoving(double now) => _placed && _duration > 0 && now - _start < _duration;

    /// <summary>Where to draw the caret at <paramref name="now"/>.</summary>
    public CaretBox At(double now)
    {
        if (!IsMoving(now)) return _to;
        var k = Ink.Motion.EaseOutCubic((now - _start) / _duration);
        return new CaretBox(
            _from.X + (_to.X - _from.X) * k,
            _from.Y + (_to.Y - _from.Y) * k,
            _from.Height + (_to.Height - _from.Height) * k);
    }
}
