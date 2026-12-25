using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Shapes;
using Quill.App.Ink;
using Quill.Core.Ink;
using Windows.Foundation;
using Windows.System;
using Path = Microsoft.UI.Xaml.Shapes.Path;
using Box = Quill.Core.Navigation.TourLayout.Box;
using TourLayout = Quill.Core.Navigation.TourLayout;

namespace Quill.App.Onboarding;

/// <summary>One stop of the tour.</summary>
/// <param name="Scene">Makes its animation.</param>
public sealed record TourStep(string Title, string Text, Func<TourScene> Scene)
{
    /// <summary>Shortcuts shown under the text: what to press or type, and what that does.</summary>
    public (string Key, string Meaning)[] Keys { get; init; } = Array.Empty<(string, string)>();
    /// <summary>Gets the window ready: opens the page, shows or hides the sidebar.</summary>
    public Action Enter { get; init; } = () => { };
    /// <summary>Runs about every second while the step shows, to keep something open that would close by itself.</summary>
    public Action Hold { get; init; } = () => { };
    /// <summary>The part of the window it's about, relative to the element given; null when that isn't showing.</summary>
    public Func<UIElement, Rect?> Target { get; init; } = _ => null;
    /// <summary>Space between that part and the card.</summary>
    public double Gap { get; init; } = 18;
}

/// <summary>
/// The tour: dims the window a little, rings the real button or place each step is about, and puts a card with a short
/// animation beside it. It covers the window, so nothing in the notes can be changed by accident until it's closed.
/// </summary>
public sealed class TourOverlay : Grid
{
    private const double CardWidth = TourScene.StageWidth + 2; // 2: its border
    private const double RingSpace = 5, RingRadius = 10, GlideSeconds = 0.42;
    private static readonly Windows.UI.ViewManagement.UISettings MotionSettings = new();

    private readonly IReadOnlyList<TourStep> _steps;
    private readonly bool _animate;
    private readonly Path _scrim;
    private readonly Border _ring, _halo, _card, _tail, _stage;
    private readonly StackPanel _words = new() { Spacing = 6 };
    private readonly StackPanel _dots;
    private readonly Button _back, _next, _skip;
    private readonly TextBlock _nextLabel;
    private int _index = -1;
    private TourScene? _scene;
    private TimeSpan _now, _sceneFrom, _glideFrom, _lookedAt, _heldAt;
    /// <summary>The ring and the card's corner: where they glide from, where to, and where they are.</summary>
    private Place _from, _to, _at;
    private Box? _target;
    private bool _closed, _placed;

    private readonly record struct Place(Box Ring, double RingOpacity, double CardX, double CardY);

    /// <summary>The tour ended, at its last step or before.</summary>
    public event Action? Closed;

    public TourOverlay(IReadOnlyList<TourStep> steps)
    {
        _steps = steps;
        try { _animate = MotionSettings.AnimationsEnabled; }
        catch { _animate = true; }

        Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent); // the ringed part takes no clicks either
        TabFocusNavigation = KeyboardNavigationMode.Cycle;
        AutomationProperties.SetAutomationId(this, "Tour");
        _scrim = new Path { Fill = Palette.Get("TourScrim"), IsHitTestVisible = false };
        Children.Add(_scrim);

        _halo = new Border { BorderBrush = Palette.Get("AccentFillColorDefaultBrush"), CornerRadius = new CornerRadius(RingRadius + 4), IsHitTestVisible = false };
        _ring = new Border { BorderBrush = Palette.Get("AccentFillColorDefaultBrush"), BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(RingRadius), IsHitTestVisible = false };

        _stage = new Border
        {
            Height = TourScene.StageHeight, Background = Palette.Get("TourStage"), CornerRadius = new CornerRadius(13, 13, 0, 0),
        };
        AutomationProperties.SetAccessibilityView(_stage, AccessibilityView.Raw); // a picture of what the text says

        _skip = Quiet(new TextBlock { Text = "Skip", FontSize = 13, Foreground = Palette.TextSecondary }, "Skip the tour", "TourSkip");
        _skip.Padding = new Thickness(8, 6, 8, 6);
        _skip.Margin = new Thickness(-8, 0, 0, 0);
        _skip.Click += (_, _) => Close();
        _back = Quiet(new Microsoft.UI.Xaml.Controls.FontIcon { Glyph = "\uE76B", FontSize = 11, Foreground = Palette.TextSecondary }, "Back", "TourBack");
        _back.Width = 32;
        _back.Click += (_, _) => Go(_index - 1);
        _nextLabel = new TextBlock { FontSize = 13 };
        _next = new Button { Content = _nextLabel, MinWidth = 72, Height = 32, Padding = new Thickness(12, 0, 12, 0), Style = (Style)Application.Current.Resources["AccentButtonStyle"] };
        AutomationProperties.SetAutomationId(_next, "TourNext");
        _next.Click += (_, _) => Go(_index + 1);
        _dots = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        foreach (var _ in steps) _dots.Children.Add(new Border { Width = 6, Height = 6, CornerRadius = new CornerRadius(3) });

        var bar = new Grid { Margin = new Thickness(0, 16, 0, 0), ColumnSpacing = 4 };
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        foreach (var (part, column) in new (FrameworkElement, int)[] { (_skip, 0), (_dots, 1), (_back, 2), (_next, 3) })
        {
            SetColumn(part, column);
            bar.Children.Add(part);
        }

        _card = new Border
        {
            Width = CardWidth, CornerRadius = new CornerRadius(14), Background = Palette.Get("TourCard"),
            BorderBrush = Palette.Get("SurfaceStrokeColorFlyoutBrush"), BorderThickness = new Thickness(1),
            Shadow = new ThemeShadow(), Translation = new System.Numerics.Vector3(0, 0, 48),
            Child = new StackPanel { Children = { _stage, new StackPanel { Padding = new Thickness(20, 16, 16, 16), Children = { _words, bar } } } },
        };
        AutomationProperties.SetAutomationId(_card, "TourCard");
        _tail = new Border
        {
            Width = 14, Height = 14, CornerRadius = new CornerRadius(2), IsHitTestVisible = false,
            RenderTransform = new RotateTransform { Angle = 45, CenterX = 7, CenterY = 7 },
        };
        Children.Add(new Canvas { Children = { _halo, _ring, _card, _tail } });

        // Keys the tour doesn't use mustn't reach the page's shortcuts behind it.
        PreviewKeyDown += OnKey;
        PointerWheelChanged += (_, e) => e.Handled = true;
        SizeChanged += (_, _) => { if (_index >= 0) Aim(glide: false); };
        Loaded += (_, _) =>
        {
            CompositionTarget.Rendering += OnFrame;
            if (_index < 0) Go(0);
        };
        Unloaded += (_, _) => CompositionTarget.Rendering -= OnFrame;
    }

    private static Button Quiet(UIElement content, string name, string id)
    {
        var b = new Button
        {
            Content = content, Height = 32, Padding = new Thickness(0), BorderThickness = new Thickness(0),
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), VerticalAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetName(b, name);
        AutomationProperties.SetAutomationId(b, id);
        return b;
    }

    private void OnKey(object sender, KeyRoutedEventArgs e)
    {
        switch (e.Key)
        {
            case VirtualKey.Escape: Close(); break;
            case VirtualKey.Right: Go(_index + 1); break;
            case VirtualKey.Left: Go(_index - 1); break;
            case VirtualKey.Tab or VirtualKey.Enter or VirtualKey.Space or VirtualKey.Shift or VirtualKey.Menu or VirtualKey.F4: return;
        }
        e.Handled = true;
    }

    public void Close()
    {
        if (_closed) return;
        _closed = true;
        CompositionTarget.Rendering -= OnFrame;
        Closed?.Invoke();
    }

    // ------------------------------------------------------------------ steps

    private void Go(int index)
    {
        if (_closed || index < 0) return;
        if (index >= _steps.Count) { Close(); return; }
        _index = index;
        var step = _steps[index];
        step.Enter();
        _heldAt = _now;

        _words.Children.Clear();
        _words.Children.Add(new TextBlock { Text = step.Title, FontSize = 17, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Foreground = Palette.TextPrimary });
        _words.Children.Add(new TextBlock { Text = step.Text, FontSize = 13, LineHeight = 19, TextWrapping = TextWrapping.Wrap, Foreground = Palette.TextSecondary });
        if (step.Keys.Length > 0) _words.Children.Add(KeyRow(step.Keys));

        _scene = step.Scene();
        _sceneFrom = _now;
        _stage.Child = _scene;
        if (_animate) _scene.Play(0);
        else _scene.ShowStill();

        for (var i = 0; i < _dots.Children.Count; i++)
        {
            var dot = (Border)_dots.Children[i];
            dot.Background = Palette.Get(i == index ? "AccentFillColorDefaultBrush" : "TourLine");
            dot.Width = i == index ? 14 : 6;
        }
        var last = index == _steps.Count - 1;
        _nextLabel.Text = index == 0 ? "Show me" : last ? "Done" : "Next";
        AutomationProperties.SetName(_next, _nextLabel.Text);
        _back.Visibility = index == 0 ? Visibility.Collapsed : Visibility.Visible;
        _skip.Visibility = last ? Visibility.Collapsed : Visibility.Visible;

        UpdateLayout();
        Aim(glide: _placed && _animate);
        _placed = true;
        if (_animate) FadeIn();
        _next.Focus(FocusState.Programmatic);
        Announce($"{step.Title}. {step.Text} Step {index + 1} of {_steps.Count}.");
    }

    private static Grid KeyRow((string Key, string Meaning)[] keys)
    {
        // Two columns of "key meaning", or one line when there are only a few.
        var columns = keys.Length > 3 ? 3 : keys.Length;
        var grid = new Grid { ColumnSpacing = 14, RowSpacing = 8, Margin = new Thickness(0, 6, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        for (var i = 0; i < columns; i++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        for (var i = 0; i < keys.Length; i++)
        {
            if (i % columns == 0) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var cap = new Border
            {
                Padding = new Thickness(6, 1, 6, 2), MinWidth = 24, CornerRadius = new CornerRadius(4),
                Background = Palette.Get("SubtleFillColorSecondaryBrush"), BorderBrush = Palette.Get("TourLine"), BorderThickness = new Thickness(1),
                Child = new TextBlock { Text = keys[i].Key, FontSize = 12, FontFamily = new FontFamily("Cascadia Mono, Consolas"), Foreground = Palette.TextPrimary, HorizontalAlignment = HorizontalAlignment.Center },
            };
            var pair = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 6,
                Children = { cap, new TextBlock { Text = keys[i].Meaning, FontSize = 12, Foreground = Palette.TextSecondary, VerticalAlignment = VerticalAlignment.Center } },
            };
            SetColumn(pair, i % columns);
            SetRow(pair, i / columns);
            grid.Children.Add(pair);
        }
        return grid;
    }

    private void FadeIn()
    {
        var story = new Storyboard();
        foreach (var part in new UIElement[] { _stage, _words })
        {
            var fade = new DoubleAnimation { From = 0, To = 1, Duration = TimeSpan.FromMilliseconds(260) };
            Storyboard.SetTarget(fade, part);
            Storyboard.SetTargetProperty(fade, "Opacity");
            story.Children.Add(fade);
        }
        story.Begin();
    }

    /// <summary>Reads the new step out in a screen reader, which otherwise only hears that Next has the focus.</summary>
    private void Announce(string text)
    {
        if (FrameworkElementAutomationPeer.FromElement(_next) is { } peer)
            peer.RaiseNotificationEvent(AutomationNotificationKind.ActionCompleted, AutomationNotificationProcessing.MostRecent, text, "QuillTour");
    }

    // ------------------------------------------------------------------ pointing

    /// <summary>The part of the window this step is about, as far as it's on screen, with a little space around it.</summary>
    private Box? FindTarget()
    {
        Rect? found;
        try { found = _steps[_index].Target(this); }
        catch (Exception ex) { App.Log("Tour target not found: " + ex.Message); return null; } // it left the window just now
        if (found is not { } r) return null;
        const double edge = 3;
        double left = Math.Max(edge, r.X - RingSpace), top = Math.Max(edge, r.Y - RingSpace);
        double right = Math.Min(ActualWidth - edge, r.Right + RingSpace), bottom = Math.Min(ActualHeight - edge, r.Bottom + RingSpace);
        return right - left < 12 || bottom - top < 12 ? null : new Box(left, top, right - left, bottom - top);
    }

    private void Aim(bool glide)
    {
        _target = FindTarget();
        _card.Measure(new Size(CardWidth, double.PositiveInfinity));
        var height = _card.DesiredSize.Height;
        var spot = TourLayout.Place(ActualWidth, ActualHeight, CardWidth, height, _target, _steps[_index].Gap);
        // With nothing to ring, the ring closes on where it was.
        var ring = _target ?? (_at.Ring.Width > 0 ? new Box(_at.Ring.CenterX, _at.Ring.CenterY, 0, 0) : new Box(ActualWidth / 2, ActualHeight / 2, 0, 0));
        _to = new Place(ring, _target is null ? 0 : 1, spot.X, spot.Y);
        PlaceTail(spot, height);
        _from = glide ? _at : _to;
        _glideFrom = _now;
        if (!glide) Show(_to);
    }

    /// <summary>The card's little corner that points at the ring.</summary>
    private void PlaceTail(TourLayout.Spot spot, double height)
    {
        const double half = 7, inset = 24;
        _tail.Visibility = _target is null || spot.Side == TourLayout.Side.None || _steps[_index].Gap > 40 ? Visibility.Collapsed : Visibility.Visible;
        if (_target is not { } t) return;
        var x = Math.Clamp(t.CenterX - spot.X, inset, CardWidth - inset);
        var y = Math.Clamp(t.CenterY - spot.Y, inset, height - inset);
        _tailAt = spot.Side switch
        {
            TourLayout.Side.Below => new Point(x - half, -half + 1),
            TourLayout.Side.Above => new Point(x - half, height - half - 1),
            TourLayout.Side.Left => new Point(CardWidth - half - 1, y - half),
            _ => new Point(-half + 1, y - half),
        };
        _tail.Background = Palette.Get(_tailAt.Y < TourScene.StageHeight - half ? "TourStage" : "TourCard");
    }

    private Point _tailAt;

    private void Show(Place at)
    {
        _at = at;
        var r = at.Ring;
        _scrim.Data = Hole(ActualWidth, ActualHeight, r);
        _ring.Opacity = at.RingOpacity;
        Canvas.SetLeft(_ring, r.X);
        Canvas.SetTop(_ring, r.Y);
        _ring.Width = r.Width;
        _ring.Height = r.Height;
        Canvas.SetLeft(_card, at.CardX);
        Canvas.SetTop(_card, at.CardY);
        Canvas.SetLeft(_tail, at.CardX + _tailAt.X);
        Canvas.SetTop(_tail, at.CardY + _tailAt.Y);
    }

    /// <summary>The whole window with a rounded opening.</summary>
    private static PathGeometry Hole(double width, double height, Box r)
    {
        var all = new PathFigure { StartPoint = new Point(0, 0), IsClosed = true };
        foreach (var p in new[] { new Point(width, 0), new Point(width, height), new Point(0, height) }) all.Segments.Add(new LineSegment { Point = p });
        var geometry = new PathGeometry { FillRule = FillRule.EvenOdd, Figures = { all } };
        var c = Math.Min(RingRadius, Math.Min(r.Width, r.Height) / 2);
        if (c < 0.5) return geometry;
        var hole = new PathFigure { StartPoint = new Point(r.X + c, r.Y), IsClosed = true };
        void Side(double x, double y, double cornerX, double cornerY)
        {
            hole.Segments.Add(new LineSegment { Point = new Point(x, y) });
            hole.Segments.Add(new ArcSegment { Size = new Size(c, c), SweepDirection = SweepDirection.Clockwise, Point = new Point(cornerX, cornerY) });
        }
        Side(r.Right - c, r.Y, r.Right, r.Y + c);
        Side(r.Right, r.Bottom - c, r.Right - c, r.Bottom);
        Side(r.X + c, r.Bottom, r.X, r.Bottom - c);
        Side(r.X, r.Y + c, r.X + c, r.Y);
        geometry.Figures.Add(hole);
        return geometry;
    }

    private void OnFrame(object? sender, object e)
    {
        _now = ((RenderingEventArgs)e).RenderingTime;
        if (_closed || _index < 0) return;
        if (_sceneFrom == TimeSpan.Zero) _sceneFrom = _now; // the first step was set up before the first frame
        if (_animate) _scene?.Play((_now - _sceneFrom).TotalSeconds);

        // The part it points at can still be moving (the sidebar slides, a page loads): keep up with it.
        if ((_now - _lookedAt).TotalMilliseconds > 150)
        {
            _lookedAt = _now;
            if ((_now - _heldAt).TotalMilliseconds > 700)
            {
                _heldAt = _now;
                _steps[_index].Hold();
            }
            var target = FindTarget();
            if (Moved(target, _target)) Aim(_animate);
        }
        if (_at != _to)
        {
            var p = Motion.EaseOutCubic((_now - _glideFrom).TotalSeconds / GlideSeconds);
            double Mix(double a, double b) => a + (b - a) * p;
            Show(p >= 1 ? _to : new Place(
                new Box(Mix(_from.Ring.X, _to.Ring.X), Mix(_from.Ring.Y, _to.Ring.Y), Mix(_from.Ring.Width, _to.Ring.Width), Mix(_from.Ring.Height, _to.Ring.Height)),
                Mix(_from.RingOpacity, _to.RingOpacity), Mix(_from.CardX, _to.CardX), Mix(_from.CardY, _to.CardY)));
        }

        // A soft glow that breathes around the ring.
        var breath = _animate ? 0.5 + 0.5 * Math.Sin(_now.TotalSeconds * 2.6) : 0.5;
        var spread = 3 + 3 * breath;
        _halo.BorderThickness = new Thickness(spread);
        _halo.Opacity = _at.RingOpacity * (0.34 - 0.16 * breath);
        Canvas.SetLeft(_halo, _at.Ring.X - spread);
        Canvas.SetTop(_halo, _at.Ring.Y - spread);
        _halo.Width = _at.Ring.Width + 2 * spread;
        _halo.Height = _at.Ring.Height + 2 * spread;
    }

    private static bool Moved(Box? a, Box? b)
    {
        if (a is not { } x || b is not { } y) return a.HasValue != b.HasValue;
        return Math.Abs(x.X - y.X) + Math.Abs(x.Y - y.Y) + Math.Abs(x.Width - y.Width) + Math.Abs(x.Height - y.Height) > 1;
    }

    // ------------------------------------------------------------------ finding parts of the window

    /// <summary>Where an element is, relative to another; null when it isn't showing.</summary>
    public static Rect? BoundsOf(FrameworkElement? element, UIElement relativeTo)
    {
        if (element is null || !element.IsLoaded || element.ActualWidth <= 0 || element.ActualHeight <= 0 || element.XamlRoot is null) return null;
        for (DependencyObject? d = element; d is not null; d = VisualTreeHelper.GetParent(d))
            if (d is UIElement { Visibility: Visibility.Collapsed }) return null;
        return element.TransformToVisual(relativeTo).TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight));
    }
}
