using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Quill.Core.Storage;
using Windows.Foundation;

namespace Quill.App.Controls;

/// <summary>
/// The expanded notebook explorer, filling the window: a big, File Explorer-style view of one level of the library at a
/// time (notebooks, then a notebook's folders, then a folder's pages) with tiles, page thumbnails, breadcrumbs and
/// file locations.
/// </summary>
public sealed class ExplorerView : Grid
{
    private readonly NotebookStore _store;
    private readonly StackPanel _breadcrumb = new() { Orientation = Orientation.Horizontal, Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
    private readonly GridView _grid = new()
    {
        SelectionMode = ListViewSelectionMode.None, IsItemClickEnabled = true, Padding = new Thickness(28, 8, 28, 28),
    };
    private readonly TextBlock _empty = new() { Foreground = Palette.TextSecondary, Margin = new Thickness(32, 24, 32, 0), TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
    private readonly Button _up, _close;
    private NavItem? _folder; // null = the library root

    public event Action<NavItem>? PageOpened;
    public event Action<NavItem, FrameworkElement, Point?>? ItemContextRequested;
    public event Action<NavItem>? OpenLocationRequested;
    public event Action? OpenLibraryFolderRequested;
    public event Action? CloseRequested;
    /// <summary>The folder being shown changed (null = all notebooks).</summary>
    public event Action<NavItem?>? FolderChanged;

    public NavItem? CurrentFolder => _folder;

    /// <summary>What the close button goes back to, e.g. "Back to the page".</summary>
    public string CloseTip { set => ToolTipService.SetToolTip(_close, value); }

    /// <param name="actions">Controls for the right of the header (search and New: the sidebar is hidden while this shows).</param>
    public ExplorerView(NotebookStore store, params FrameworkElement[] actions)
    {
        _store = store;
        Background = Palette.Get("LayerFillColorDefaultBrush");
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        _up = IconButton("", "Up one level");
        _up.Click += (_, _) => GoUp();
        var openHere = IconButton("", "Open this location in File Explorer");
        openHere.Click += (_, _) =>
        {
            if (_folder is null) OpenLibraryFolderRequested?.Invoke();
            else OpenLocationRequested?.Invoke(_folder);
        };
        _close = IconButton("", "Back");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(_close, "ExplorerClose");
        _close.Click += (_, _) => CloseRequested?.Invoke();

        var header = new Grid { Padding = new Thickness(24, 16, 20, 8), ColumnSpacing = 6 };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.Children.Add(_up);
        var actionRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(8, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center };
        foreach (var a in actions) actionRow.Children.Add(a);
        Grid.SetColumn(actionRow, 2); header.Children.Add(actionRow);
        var crumbScroll = new ScrollViewer
        {
            Content = _breadcrumb, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalScrollMode = ScrollMode.Enabled, VerticalScrollMode = ScrollMode.Disabled,
        };
        Grid.SetColumn(crumbScroll, 1); header.Children.Add(crumbScroll);
        Grid.SetColumn(openHere, 3); header.Children.Add(openHere);
        Grid.SetColumn(_close, 4); header.Children.Add(_close);
        Children.Add(header);

        SetRow(_empty, 1);
        Children.Add(_empty);

        _grid.ItemClick += (_, e) =>
        {
            if (e.ClickedItem is FrameworkElement { Tag: NavItem item }) Open(item);
        };
        _grid.ItemContainerTransitions = new TransitionCollection { new EntranceThemeTransition { IsStaggeringEnabled = true } };
        SetRow(_grid, 2);
        Children.Add(_grid);
    }

    /// <summary>Shows the contents of a notebook or folder (null = all notebooks).</summary>
    public void Show(NavItem? folder)
    {
        // Drop a folder that no longer exists (e.g. deleted in File Explorer).
        if (folder is not null && _store.GetPath(folder.Id) is null) folder = null;
        _folder = folder;
        RenderBreadcrumb();
        _grid.Items.Clear();
        var items = new List<(NavItem Item, string Detail)>();
        if (folder is null)
        {
            foreach (var nb in _store.GetNotebooks())
            {
                var n = _store.GetSections(nb.Id).Count;
                items.Add((new NavItem(NavKind.Notebook, nb.Id, nb.Title, nb.Color), n == 1 ? "1 folder" : $"{n} folders"));
            }
            _empty.Text = "No notebooks yet. Use New to make one.";
        }
        else if (folder.Kind == NavKind.Notebook)
        {
            foreach (var s in _store.GetSections(folder.Id))
            {
                var n = _store.GetPages(s.Id).Count;
                items.Add((new NavItem(NavKind.Section, s.Id, s.Title), n == 1 ? "1 page" : $"{n} pages"));
            }
            _empty.Text = "This notebook has no folders yet.";
        }
        else
        {
            foreach (var p in _store.GetPages(folder.Id))
                items.Add((new NavItem(NavKind.Page, p.Id, p.Title), "Edited " + Friendly(p.UpdatedAt)));
            _empty.Text = "This folder has no pages yet.";
        }
        foreach (var (item, detail) in items) _grid.Items.Add(Tile(item, detail));
        _empty.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _up.IsEnabled = folder is not null;
        FolderChanged?.Invoke(folder);
    }

    /// <summary>Re-reads the current level (after something changed).</summary>
    public void Refresh() => Show(_folder is null ? null : Current(_folder));

    private NavItem? Current(NavItem item) => item.Kind switch
    {
        NavKind.Notebook => _store.GetNotebook(item.Id) is { } nb ? item with { Title = nb.Title, Color = nb.Color } : null,
        NavKind.Section => _store.GetSection(item.Id) is { } s ? item with { Title = s.Title } : null,
        _ => item,
    };

    private void Open(NavItem item)
    {
        if (item.Kind == NavKind.Page) PageOpened?.Invoke(item);
        else Show(item);
    }

    private void GoUp()
    {
        if (_folder is null) return;
        if (_folder.Kind == NavKind.Section && _store.GetSection(_folder.Id) is { } s && _store.GetNotebook(s.NotebookId) is { } nb)
            Show(new NavItem(NavKind.Notebook, nb.Id, nb.Title, nb.Color));
        else Show(null);
    }

    private void RenderBreadcrumb()
    {
        _breadcrumb.Children.Clear();
        var trail = new List<NavItem?> { null };
        if (_folder is { Kind: NavKind.Section } && _store.GetSection(_folder.Id) is { } s && _store.GetNotebook(s.NotebookId) is { } nb)
            trail.Add(new NavItem(NavKind.Notebook, nb.Id, nb.Title, nb.Color));
        if (_folder is not null) trail.Add(_folder);
        for (int i = 0; i < trail.Count; i++)
        {
            var target = trail[i];
            if (i > 0) _breadcrumb.Children.Add(new FontIcon { Glyph = "", FontSize = 10, Opacity = 0.6, Margin = new Thickness(4, 0, 4, 0) });
            var last = i == trail.Count - 1;
            var crumb = new HyperlinkButton
            {
                Content = new TextBlock
                {
                    Text = target?.DisplayTitle ?? "All notebooks",
                    Style = (Style)Application.Current.Resources[last ? "SubtitleTextBlockStyle" : "BodyStrongTextBlockStyle"],
                },
                Foreground = last ? Palette.TextPrimary : Palette.TextSecondary,
                Padding = new Thickness(6, 2, 6, 2),
            };
            crumb.Click += (_, _) => Show(target);
            _breadcrumb.Children.Add(crumb);
        }
    }

    private FrameworkElement Tile(NavItem item, string detail)
    {
        var isPage = item.Kind == NavKind.Page;
        var tile = new Grid
        {
            Width = isPage ? 194 : 176, Height = isPage ? 270 : 148, Padding = new Thickness(14, 12, 8, 12), Tag = item, CornerRadius = new CornerRadius(8),
            Background = Palette.Get("CardBackgroundFillColorDefaultBrush"),
            BorderBrush = Palette.Get("CardStrokeColorDefaultBrush"), BorderThickness = new Thickness(1),
        };
        tile.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        tile.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        tile.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        if (isPage)
            tile.Children.Add(new PageThumbnail(_store, item.Id, 138)
            {
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            });
        var icon = new FontIcon { Glyph = item.Glyph, FontSize = 34, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
        if (item.Kind == NavKind.Notebook && item.Color != 0)
            icon.Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(0xFF, (byte)(item.Color >> 16), (byte)(item.Color >> 8), (byte)item.Color));
        else if (item.Kind == NavKind.Section)
            icon.Foreground = Palette.Get("AccentFillColorDefaultBrush");
        if (!isPage) tile.Children.Add(icon);

        var location = IconButton("", "Open file location");
        location.HorizontalAlignment = HorizontalAlignment.Right;
        location.VerticalAlignment = VerticalAlignment.Top;
        location.Opacity = 0.7;
        if (isPage) location.Margin = new Thickness(0, -6, -4, 0); // clear of the thumbnail
        location.Click += (_, _) => OpenLocationRequested?.Invoke(item);
        tile.Children.Add(location);

        var title = new TextBlock
        {
            Text = item.DisplayTitle, TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis,
            Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"], Margin = new Thickness(0, 0, 6, 2),
        };
        SetRow(title, 1);
        tile.Children.Add(title);
        var sub = new TextBlock { Text = detail, Foreground = Palette.TextSecondary, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis };
        SetRow(sub, 2);
        tile.Children.Add(sub);

        tile.ContextRequested += (_, e) =>
        {
            ItemContextRequested?.Invoke(item, tile, e.TryGetPosition(tile, out var pt) ? pt : null);
            e.Handled = true;
        };
        ToolTipService.SetToolTip(tile, item.Kind == NavKind.Page ? "Open" : $"Open {item.KindName}");
        return tile;
    }

    private static Button IconButton(string glyph, string tip)
    {
        var b = new Button
        {
            Content = new FontIcon { Glyph = glyph, FontSize = 14 }, Padding = new Thickness(8, 6, 8, 6),
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), BorderThickness = new Thickness(0),
        };
        ToolTipService.SetToolTip(b, tip);
        return b;
    }

    private static string Friendly(DateTimeOffset d)
    {
        var local = d.ToLocalTime();
        var days = (DateTime.Today - local.Date).TotalDays;
        return days switch
        {
            < 1 => local.ToString("h:mm tt"),
            < 2 => "yesterday",
            < 7 => local.ToString("dddd"),
            _ => local.Year == DateTime.Today.Year ? local.ToString("d MMM") : local.ToString("d MMM yyyy"),
        };
    }
}
