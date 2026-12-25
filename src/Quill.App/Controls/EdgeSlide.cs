using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;

namespace Quill.App.Controls;

/// <summary>
/// Slides an element sideways from wherever it is right now, so turning round half-way doesn't jump. Everything slid in
/// the same moment moves together, and it runs on the compositor, so a page loading meanwhile doesn't hold it up.
/// </summary>
public sealed class EdgeSlide
{
    private readonly TranslateTransform _shift = new();
    private Storyboard? _story;
    private double _to;

    public EdgeSlide(UIElement element) => element.RenderTransform = _shift;

    /// <param name="x">How far to the right of its place in the layout it ends up.</param>
    /// <param name="leaving">Starts gently too, for something on its way out.</param>
    /// <param name="done">Runs when it gets there, unless it was sent elsewhere first.</param>
    public void To(double x, bool leaving = false, Action? done = null)
    {
        if (_to == x) return;
        _to = x;
        var move = new DoubleAnimation
        {
            To = x, Duration = TimeSpan.FromMilliseconds(leaving ? 300 : 240),
            EasingFunction = new CubicEase { EasingMode = leaving ? EasingMode.EaseInOut : EasingMode.EaseOut },
        };
        Storyboard.SetTarget(move, _shift);
        Storyboard.SetTargetProperty(move, "X");
        var story = _story = new Storyboard { Children = { move } };
        story.Completed += (_, _) => { if (_story == story) done?.Invoke(); };
        story.Begin();
    }

    /// <summary>Puts it there at once.</summary>
    public void Jump(double x)
    {
        _to = x;
        _story?.Stop();
        _story = null;
        _shift.X = x;
    }
}
