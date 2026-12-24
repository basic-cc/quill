using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Quill.Core.Storage;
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
/// The sidebar tree: notebooks › folders › pages, with a preview thumbnail for each page. Each row shows an "open file location" button when you hover it
/// (or when it's selected), and supports right-click / press-and-hold menus.
/// </summary>
public sealed class NavTree : StackPanel
{
    private const int ThumbnailWidth = 30;
    private readonly NotebookStore _store;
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

    public NavTree(NotebookStore store)
    {
        _store = store;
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

    public void Toggle(string id)
    {
        if (!Collapsed.Remove(id)) Collapsed.Add(id);
        Render();
        CollapsedChanged?.Invoke();
    }

    private void Render()
    {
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
        var isPage = item.Kind == NavKind.Page;
        var row = new Grid
        {
            Height = isPage ? 46 : 34,
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(4 + depth * 16, 0, 2, 0),
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            Tag = item.Id,
        };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(isPage ? 8 : 22) }); // pages have no chevron
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(isPage ? ThumbnailWidth + 10 : 26) });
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

        FrameworkElement icon = isPage
            ? new PageThumbnail(_store, item.Id, ThumbnailWidth)
            : new FontIcon { Glyph = item.Glyph, FontSize = 15 };
        icon.VerticalAlignment = VerticalAlignment.Center;
        icon.HorizontalAlignment = HorizontalAlignment.Left;
        if (icon is FontIcon glyph && item.Kind == NavKind.Notebook && item.Color != 0)
            glyph.Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(0xFF, (byte)(item.Color >> 16), (byte)(item.Color >> 8), (byte)item.Color));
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
