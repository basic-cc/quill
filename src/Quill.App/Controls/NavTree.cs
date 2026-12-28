using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Foundation;

namespace Quill.App.Controls;

public enum NavKind { Notebook, Section, Page }

/// <summary>A notebook, folder (section) or page in the sidebar and the explorer view.</summary>
public sealed record NavItem(NavKind Kind, string Id, string Title, uint Color = 0)
{
    public string DisplayTitle => string.IsNullOrWhiteSpace(Title) ? (Kind == NavKind.Page ? "Untitled page" : "Untitled") : Title;
    public override string ToString() => DisplayTitle;

    public string Glyph => Kind switch
    {
        NavKind.Notebook => "",
        NavKind.Section => "",
        _ => "",
    };

    public string KindName => Kind switch
    {
        NavKind.Notebook => "notebook",
        NavKind.Section => "folder",
        _ => "page",
    };
}

public sealed class NavNode
{
    public NavNode(NavItem item) => Item = item;
    public NavItem Item { get; set; }
    public List<NavNode> Children { get; } = new();
}

/// <summary>
/// The sidebar tree: notebooks › folders › pages. Each row shows an "open file location" button when you hover it
/// (or when it's selected), and supports right-click / press-and-hold menus.
/// </summary>
public sealed class NavTree : StackPanel
{
    private List<NavNode> _roots = new();
    private readonly Dictionary<string, NavNode> _byId = new();
    private readonly Dictionary<string, NavNode?> _parents = new();
    private readonly Dictionary<string, Grid> _rows = new();
    private string? _selectedId;

    /// <summary>Notebook/folder ids the user collapsed.</summary>
    public HashSet<string> Collapsed { get; } = new();

    public event Action<NavItem>? ItemInvoked;
    public event Action<NavItem, FrameworkElement, Point?>? ItemContextRequested;
    public event Action<NavItem>? OpenLocationRequested;
    /// <summary>A notebook or folder was expanded or collapsed.</summary>
    public event Action? CollapsedChanged;

    public NavTree()
    {
        Spacing = 1;
        Padding = new Thickness(6, 0, 6, 8);
    }

    public string? SelectedId
    {
        get => _selectedId;
        set
        {
            var old = _selectedId;
            _selectedId = value;
            if (old is not null && _rows.TryGetValue(old, out var o)) ApplyRowStyle(o, false, false);
            if (value is not null && _rows.TryGetValue(value, out var n)) ApplyRowStyle(n, true, false);
        }
    }

    public NavItem? Find(string id) => _byId.TryGetValue(id, out var n) ? n.Item : null;

    public void SetItems(List<NavNode> roots)
    {
        _roots = roots;
        _byId.Clear();
        _parents.Clear();
        void Index(NavNode n, NavNode? parent)
        {
            _byId[n.Item.Id] = n;
            _parents[n.Item.Id] = parent;
            foreach (var c in n.Children) Index(c, n);
        }
        foreach (var r in roots) Index(r, null);
        Render();
    }

    public void UpdateTitle(string id, string title)
    {
        if (!_byId.TryGetValue(id, out var node)) return;
        node.Item = node.Item with { Title = title };
        if (_rows.TryGetValue(id, out var row) && row.Children.OfType<TextBlock>().FirstOrDefault() is { } label)
            label.Text = node.Item.DisplayTitle;
    }

    /// <summary>Expands the parents of <paramref name="id"/>, selects it and scrolls it into view.</summary>
    public void Reveal(string id)
    {
        bool expanded = false;
        for (var p = _parents.GetValueOrDefault(id); p is not null; p = _parents.GetValueOrDefault(p.Item.Id))
            expanded |= Collapsed.Remove(p.Item.Id);
        if (expanded) Render();
        SelectedId = id;
        if (_rows.TryGetValue(id, out var row))
            row.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = true, VerticalAlignmentRatio = 0.4 });
    }

    /// <summary>The ⋯ button on an item's row, for the tour. It shows while the item is selected.</summary>
    public FrameworkElement? MoreButton(string id) =>
        _rows.TryGetValue(id, out var row) ? row.Children.OfType<StackPanel>().FirstOrDefault()?.Children.LastOrDefault() as FrameworkElement : null;

    public void Toggle(string id)
    {
        if (!Collapsed.Remove(id)) Collapsed.Add(id);
        Render();
        CollapsedChanged?.Invoke();
    }

    // ------------------------------------------------------------------ scroll progress

    /// <summary>Colours the row being scrolled to, from the left. One is enough: only one row fills at a time.</summary>
    private Border? _fill;
    private double _filled, _fillTarget;
    private bool _filling;
    private TimeSpan _lastFrame;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _fillForget;

    /// <summary>Fills the row of the page being scrolled to with colour, as far as the scroll has come. Null empties it again.</summary>
    /// <param name="amount">0 to 1.</param>
    public void ShowProgress(string? id, double amount)
    {
        // A page in a collapsed folder or notebook fills that one's row.
        while (id is not null && !_rows.ContainsKey(id)) id = _parents.GetValueOrDefault(id)?.Item.Id;
        if (id is null) _fillTarget = 0;
        else
        {
            var row = _rows[id];
            if (_fill?.Parent != row || _fill.Opacity < 1)
            {
                ClearProgress();
                _fill = new Border
                {
                    CornerRadius = new CornerRadius(5), IsHitTestVisible = false,
                    Margin = new Thickness(-row.Padding.Left, 0, -row.Padding.Right, 0),
                    Background = new LinearGradientBrush
                    {
                        StartPoint = new Point(0, 0.5), EndPoint = new Point(1, 0.5), GradientStops = { new GradientStop(), new GradientStop() },
                    },
                };
                Grid.SetColumnSpan(_fill, 4);
                row.Children.Insert(0, _fill);
            }
            _fillTarget = Math.Clamp(amount, 0, 1);
            if (_fillForget is null)
            {
                _fillForget = DispatcherQueue.CreateTimer();
                _fillForget.IsRepeating = false;
                _fillForget.Interval = TimeSpan.FromMilliseconds(Quill.Core.Navigation.PageFlip.ForgetMs);
                _fillForget.Tick += (_, _) => ShowProgress(null, 0);
            }
            _fillForget.Stop();
            _fillForget.Start();
        }
        if (_fill is null || _filling) return;
        _filling = true;
        _lastFrame = TimeSpan.Zero;
        CompositionTarget.Rendering += OnFillFrame;
    }

    /// <summary>The page scrolled to was opened: its row fills up and the colour fades away.</summary>
    public void FinishProgress(string id)
    {
        ShowProgress(id, 1);
        if (_fill is not { } fill) return;
        _fillForget?.Stop();
        StopFilling();
        _filled = 1;
        DrawFill();
        var fade = new DoubleAnimation { To = 0, Duration = TimeSpan.FromMilliseconds(350) };
        Storyboard.SetTarget(fade, fill);
        Storyboard.SetTargetProperty(fade, "Opacity");
        var story = new Storyboard { Children = { fade } };
        story.Completed += (_, _) => { if (_fill == fill) ClearProgress(); };
        story.Begin();
    }

    private void ClearProgress()
    {
        StopFilling();
        _fillForget?.Stop();
        _filled = _fillTarget = 0;
        if (_fill?.Parent is Grid row) row.Children.Remove(_fill);
        _fill = null;
    }

    private void StopFilling()
    {
        if (!_filling) return;
        _filling = false;
        CompositionTarget.Rendering -= OnFillFrame;
    }

    private void OnFillFrame(object? sender, object e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        var seconds = _lastFrame == TimeSpan.Zero ? 1 / 60.0 : Math.Clamp((now - _lastFrame).TotalSeconds, 0, 0.1);
        _lastFrame = now;
        _filled += (_fillTarget - _filled) * (1 - Math.Exp(-seconds * 13));
        if (Math.Abs(_fillTarget - _filled) < 0.005)
        {
            _filled = _fillTarget;
            StopFilling();
            if (_filled == 0) { ClearProgress(); return; }
        }
        DrawFill();
    }

    private void DrawFill()
    {
        if (_fill?.Background is not LinearGradientBrush brush) return;
        const double soft = 0.14; // half the width of the gradient's edge, as on the page wheel
        var accent = ((SolidColorBrush)Palette.Get("AccentFillColorDefaultBrush")).Color;
        var edge = -soft + _filled * (1 + 2 * soft);
        brush.GradientStops[0].Color = Windows.UI.Color.FromArgb(128, accent.R, accent.G, accent.B);
        brush.GradientStops[0].Offset = Math.Clamp(edge - soft, 0, 1);
        brush.GradientStops[1].Color = Windows.UI.Color.FromArgb(0, accent.R, accent.G, accent.B);
        brush.GradientStops[1].Offset = Math.Clamp(edge + soft, 0, 1);
    }

    private void Render()
    {
        ClearProgress();
        Children.Clear();
        _rows.Clear();
        void Add(NavNode n, int depth)
        {
            var row = BuildRow(n, depth);
            _rows[n.Item.Id] = row;
            Children.Add(row);
            if (n.Item.Kind != NavKind.Page && !Collapsed.Contains(n.Item.Id))
                foreach (var c in n.Children) Add(c, depth + 1);
        }
        foreach (var r in _roots) Add(r, 0);
        if (_roots.Count == 0)
            Children.Add(new TextBlock
            {
                Text = "No notebooks yet. Use New to make one.", Foreground = Palette.TextSecondary, Margin = new Thickness(10, 8, 10, 8), TextWrapping = TextWrapping.Wrap,
            });
    }

    private Grid BuildRow(NavNode node, int depth)
    {
        var item = node.Item;
        var row = new Grid
        {
            Height = 34,
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(4 + depth * 16, 0, 2, 0),
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            Tag = item.Id,
        };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        // Selection pill on the left edge.
        var pill = new Border
        {
            Width = 3, Height = 16, CornerRadius = new CornerRadius(1.5), HorizontalAlignment = HorizontalAlignment.Left,
            Background = Palette.Get("AccentFillColorDefaultBrush"),
            Margin = new Thickness(-4 - depth * 16, 0, 0, 0), Visibility = Visibility.Collapsed,
        };
        row.Children.Add(pill);

        if (item.Kind != NavKind.Page && node.Children.Count > 0)
        {
            var collapsed = Collapsed.Contains(item.Id);
            var chevron = new FontIcon
            {
                Glyph = collapsed ? "" : "", FontSize = 10, Opacity = 0.7,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            };
            var chevronHit = new Border { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), Child = chevron };
            chevronHit.Tapped += (_, e) => { e.Handled = true; Toggle(item.Id); };
            row.Children.Add(chevronHit);
        }

        var icon = new FontIcon
        {
            Glyph = item.Glyph, FontSize = 15, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left,
            Opacity = item.Kind == NavKind.Page ? 0.75 : 1,
        };
        if (item.Kind == NavKind.Notebook && item.Color != 0)
            icon.Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(0xFF, (byte)(item.Color >> 16), (byte)(item.Color >> 8), (byte)item.Color));
        Grid.SetColumn(icon, 1);
        row.Children.Add(icon);

        var label = new TextBlock
        {
            Text = item.DisplayTitle, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
            FontWeight = item.Kind == NavKind.Notebook ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
        };
        Grid.SetColumn(label, 2);
        row.Children.Add(label);

        var location = new Button
        {
            Content = new FontIcon { Glyph = "", FontSize = 13 },
            Padding = new Thickness(6, 4, 6, 4), Margin = new Thickness(4, 0, 0, 0),
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), BorderThickness = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Center, Opacity = 0,
        };
        ToolTipService.SetToolTip(location, "Open file location");
        location.Tapped += (_, e) => e.Handled = true;
        location.Click += (_, _) => OpenLocationRequested?.Invoke(_byId.TryGetValue(item.Id, out var n) ? n.Item : item);
        var more = new Button
        {
            Content = new FontIcon { Glyph = "\uE712", FontSize = 13 },
            Padding = new Thickness(6, 4, 6, 4),
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), BorderThickness = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Center, Opacity = 0,
        };
        ToolTipService.SetToolTip(more, "More options");
        more.Tapped += (_, e) => e.Handled = true;
        more.Click += (_, _) => ItemContextRequested?.Invoke(_byId.TryGetValue(item.Id, out var n) ? n.Item : item, more, null);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Children = { location, more } };
        Grid.SetColumn(buttons, 3);
        row.Children.Add(buttons);

        row.PointerEntered += (_, _) => ApplyRowStyle(row, item.Id == _selectedId, true);
        row.PointerExited += (_, _) => ApplyRowStyle(row, item.Id == _selectedId, false);
        row.PointerCanceled += (_, _) => ApplyRowStyle(row, item.Id == _selectedId, false);
        row.Tapped += (_, e) =>
        {
            if (e.Handled) return;
            var current = _byId.TryGetValue(item.Id, out var n) ? n.Item : item;
            if (current.Kind != NavKind.Page && node.Children.Count > 0 && current.Id == _selectedId) Toggle(current.Id);
            SelectedId = current.Id;
            e.Handled = true; // a tap that reaches the sidebar itself expands it
            ItemInvoked?.Invoke(current);
        };
        row.ContextRequested += (s, e) =>
        {
            var current = _byId.TryGetValue(item.Id, out var n) ? n.Item : item;
            ItemContextRequested?.Invoke(current, row, e.TryGetPosition(row, out var pt) ? pt : null);
            e.Handled = true;
        };

        ApplyRowStyle(row, item.Id == _selectedId, false);
        return row;
    }

    private static void ApplyRowStyle(Grid row, bool selected, bool hover)
    {
        row.Background = selected
            ? Palette.Get("SubtleFillColorSecondaryBrush")
            : hover ? Palette.Get("SubtleFillColorTertiaryBrush") : new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        foreach (var child in row.Children)
        {
            if (child is Border { Width: 3 } pill) pill.Visibility = selected ? Visibility.Visible : Visibility.Collapsed;
            if (child is StackPanel buttons)
                foreach (var b in buttons.Children.OfType<Button>())
                {
                    b.Opacity = selected || hover ? 0.85 : 0;
                    b.IsHitTestVisible = selected || hover;
                }
        }
    }
}
