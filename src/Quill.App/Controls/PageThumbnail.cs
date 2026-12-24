using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Quill.Core.Export;
using Quill.Core.Storage;

namespace Quill.App.Controls;

/// <summary>
/// A small picture of a page, shaped like a sheet of paper: the preview stored in the page's file (see
/// <see cref="NotebookStore.GetPreview"/>), read in the background once the thumbnail is near the visible area. Shows
/// the page icon until then, and for pages that are only in the cloud. Follows edits as the preview is redrawn.
/// </summary>
public sealed class PageThumbnail : Grid
{
    private const int CacheLimit = 300;
    /// <summary>How far outside the visible area a thumbnail starts loading.</summary>
    private const double LoadAhead = 300;

    private static readonly Dictionary<(string Id, int Width), (DateTimeOffset Edited, BitmapImage Image)> Cache = new(); // UI thread only
    private static readonly SemaphoreSlim Readers = new(2);
    private static event Action<string>? Redrawn; // UI thread only
    private static NotebookStore? _watched;

    private readonly NotebookStore _store;
    private readonly string _pageId;
    private readonly int _width;
    private readonly DateTimeOffset _edited;
    private readonly Image _image = new() { Stretch = Stretch.UniformToFill, Visibility = Visibility.Collapsed };
    private readonly FontIcon _icon;
    private bool _wanted = true, _near;
    private int _version;

    public PageThumbnail(NotebookStore store, string pageId, int width)
    {
        _store = store;
        _pageId = pageId;
        _width = width;
        _edited = store.GetPageHeader(pageId)?.UpdatedAt ?? default;
        Watch(store);

        Width = width;
        Height = Math.Round((double)width * PagePreview.Height / PagePreview.Width);
        CornerRadius = new CornerRadius(width < 60 ? 3 : 5);
        BorderThickness = new Thickness(1);
        BorderBrush = Palette.Get("ControlStrokeColorDefaultBrush");
        Background = Palette.Get("SubtleFillColorTertiaryBrush");
        IsHitTestVisible = false;
        _icon = new FontIcon
        {
            Glyph = new NavItem(NavKind.Page, pageId, "").Glyph, FontSize = width < 60 ? 13 : 30, Foreground = Palette.TextSecondary,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        // Decoration: the row or tile around it already has the page's name.
        AutomationProperties.SetAccessibilityView(_image, AccessibilityView.Raw);
        AutomationProperties.SetAccessibilityView(_icon, AccessibilityView.Raw);
        Children.Add(_icon);
        Children.Add(_image);

        if (Cache.TryGetValue((pageId, width), out var cached))
        {
            ShowImage(cached.Image);
            _wanted = cached.Edited != _edited;
        }

        Loaded += (_, _) => { Redrawn -= OnRedrawn; Redrawn += OnRedrawn; };
        Unloaded += (_, _) => Redrawn -= OnRedrawn;
        EffectiveViewportChanged += (_, e) =>
        {
            _near = e.BringIntoViewDistanceY < LoadAhead && e.BringIntoViewDistanceX < LoadAhead;
            LoadIfNeeded();
        };
    }

    private static void Watch(NotebookStore store)
    {
        if (_watched == store) return;
        _watched = store;
        var dq = DispatcherQueue.GetForCurrentThread();
        store.PreviewChanged += id => dq.TryEnqueue(() =>
        {
            foreach (var key in Cache.Keys.Where(k => k.Id == id).ToList()) Cache.Remove(key);
            Redrawn?.Invoke(id);
        });
    }

    private void OnRedrawn(string pageId)
    {
        if (pageId != _pageId) return;
        _wanted = true;
        _version++; // a read already under way may have the old picture
        LoadIfNeeded();
    }

    private async void LoadIfNeeded()
    {
        if (!_wanted || !_near) return;
        _wanted = false;
        var version = ++_version;
        try
        {
            byte[]? png;
            await Readers.WaitAsync();
            try { png = await Task.Run(() => _store.GetPreview(_pageId)); }
            finally { Readers.Release(); }
            if (png is null || version != _version) return;

            var image = new BitmapImage { DecodePixelType = DecodePixelType.Logical, DecodePixelWidth = _width };
            using (var stream = new MemoryStream(png))
                await image.SetSourceAsync(stream.AsRandomAccessStream());
            if (version != _version) return;
            if (Cache.Count >= CacheLimit) Cache.Clear();
            Cache[(_pageId, _width)] = (_edited, image);
            ShowImage(image);
        }
        catch (Exception ex)
        {
            App.Log("Page thumbnail not shown: " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    private void ShowImage(BitmapImage image)
    {
        _image.Source = image;
        _image.Visibility = Visibility.Visible;
        _icon.Visibility = Visibility.Collapsed;
    }
}
