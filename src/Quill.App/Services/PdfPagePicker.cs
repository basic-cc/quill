using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Quill.Core.Import;
using Windows.Data.Pdf;
using Windows.Storage;
using Windows.Storage.Streams;

namespace Quill.App.Services;

/// <summary>
/// Before a PDF is imported: a dialog with a thumbnail of every page and a checkbox on each, so you can pick which
/// pages to bring in. Also takes typed ranges ("1-3, 7").
/// </summary>
public static class PdfPagePicker
{
    private const double ThumbWidth = 132;

    /// <summary>
    /// Shows the picker for the PDF at <paramref name="path"/>. Returns the chosen 0-based page indexes in order, or
    /// null if cancelled. A one-page PDF skips the dialog.
    /// </summary>
    public static async Task<IReadOnlyList<uint>?> PickAsync(string path, XamlRoot root)
    {
        var file = await StorageFile.GetFileFromPathAsync(path);
        var pdf = await PdfDocument.LoadFromFileAsync(file);
        var count = (int)pdf.PageCount;
        if (count <= 1) return count == 1 ? new uint[] { 0 } : Array.Empty<uint>();

        var grid = new GridView
        {
            SelectionMode = ListViewSelectionMode.Multiple,
            IsMultiSelectCheckBoxEnabled = true,
            Height = 470,
            Padding = new Thickness(0, 4, 0, 4),
        };
        var thumbs = new Image[count];
        for (int i = 0; i < count; i++)
        {
            Windows.Foundation.Size size;
            using (var pg = pdf.GetPage((uint)i)) size = pg.Size;
            var h = ThumbWidth * size.Height / Math.Max(1, size.Width);
            thumbs[i] = new Image { Width = ThumbWidth, Height = Math.Min(h, ThumbWidth * 1.6), Stretch = Stretch.Uniform };
            var paper = new Border
            {
                Background = new SolidColorBrush(Microsoft.UI.Colors.White),
                BorderBrush = Palette.Get("CardStrokeColorDefaultBrush"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(3),
                Child = thumbs[i],
            };
            var cell = new StackPanel { Margin = new Thickness(6), Spacing = 4 };
            cell.Children.Add(paper);
            cell.Children.Add(new TextBlock { Text = (i + 1).ToString(), HorizontalAlignment = HorizontalAlignment.Center, Foreground = Palette.TextSecondary, FontSize = 12 });
            grid.Items.Add(cell);
        }

        var status = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Opacity = 0.8 };
        var range = new TextBox { PlaceholderText = "Pages, e.g. 1-3, 7", Width = 180 };
        var all = new Button { Content = "Select all" };
        var none = new Button { Content = "Select none" };
        var bar = new Grid { ColumnSpacing = 8, Margin = new Thickness(0, 0, 0, 8) };
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (int c = 0; c < 3; c++) bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bar.Children.Add(status);
        bar.Children.Add(range); Grid.SetColumn(range, 1);
        bar.Children.Add(all); Grid.SetColumn(all, 2);
        bar.Children.Add(none); Grid.SetColumn(none, 3);

        var content = new Grid { Width = 680 };
        content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        content.Children.Add(bar);
        content.Children.Add(grid); Grid.SetRow(grid, 1);

        var dlg = new ContentDialog
        {
            Title = $"Import “{Path.GetFileNameWithoutExtension(path)}”",
            Content = content,
            PrimaryButtonText = "Import",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = root, RequestedTheme = (root.Content as FrameworkElement)?.ActualTheme ?? ElementTheme.Default,
        };
        dlg.Resources["ContentDialogMaxWidth"] = 760.0;
        dlg.Resources["ContentDialogMaxHeight"] = 900.0;

        var syncingRange = false;
        void Refresh()
        {
            var n = grid.SelectedItems.Count;
            status.Text = $"{n} of {count} pages selected";
            dlg.PrimaryButtonText = n == count ? "Import all pages" : n == 1 ? "Import 1 page" : $"Import {n} pages";
            dlg.IsPrimaryButtonEnabled = n > 0;
        }
        List<int> Selected() => grid.SelectedItems.Select(x => grid.Items.IndexOf(x)).Where(i => i >= 0).OrderBy(i => i).ToList();

        grid.SelectionChanged += (_, _) =>
        {
            Refresh();
            if (!syncingRange) range.Text = Selected().Count == count ? "" : PageRanges.Format(Selected());
        };
        all.Click += (_, _) => grid.SelectAll();
        none.Click += (_, _) => grid.SelectedItems.Clear();
        void ApplyRange()
        {
            var pages = PageRanges.Parse(range.Text, count);
            if (pages is null || range.Text.Trim().Length == 0) return;
            syncingRange = true;
            grid.SelectedItems.Clear();
            foreach (var p in pages) grid.SelectRange(new Microsoft.UI.Xaml.Data.ItemIndexRange(p, 1));
            syncingRange = false;
            Refresh();
            if (pages.Count > 0) grid.ScrollIntoView(grid.Items[pages[0]]);
        }
        range.TextChanged += (_, _) => { if (range.FocusState != FocusState.Unfocused) ApplyRange(); };
        range.KeyDown += (_, e) =>
        {
            if (e.Key == Windows.System.VirtualKey.Enter) { ApplyRange(); e.Handled = true; }
        };

        grid.Loaded += (_, _) =>
        {
            syncingRange = true;
            grid.SelectAll();
            syncingRange = false;
            Refresh();
        };
        Refresh();

        // Render thumbnails in the background while the dialog is open.
        using var cts = new CancellationTokenSource();
        var renderTask = RenderThumbnailsAsync(pdf, thumbs, cts.Token);
        var result = await Dialogs.ShowOneAsync(dlg);
        cts.Cancel();
        try { await renderTask; } catch { /* cancelled */ }

        if (result != ContentDialogResult.Primary) return null;
        return Selected().Select(i => (uint)i).ToList();
    }

    private static async Task RenderThumbnailsAsync(PdfDocument pdf, Image[] thumbs, CancellationToken ct)
    {
        var scale = thumbs.FirstOrDefault()?.XamlRoot?.RasterizationScale ?? 1.5;
        for (uint i = 0; i < thumbs.Length; i++)
        {
            if (ct.IsCancellationRequested) return;
            try
            {
                using var page = pdf.GetPage(i);
                using var stream = new InMemoryRandomAccessStream();
                await page.RenderToStreamAsync(stream, new PdfPageRenderOptions
                {
                    DestinationWidth = (uint)(ThumbWidth * Math.Max(1, scale)),
                    BackgroundColor = Windows.UI.Color.FromArgb(255, 255, 255, 255),
                });
                if (ct.IsCancellationRequested) return;
                stream.Seek(0);
                var bmp = new BitmapImage();
                await bmp.SetSourceAsync(stream);
                thumbs[i].Source = bmp;
            }
            catch (Exception ex)
            {
                App.Log($"PDF thumbnail {i} failed: {ex.Message}");
            }
        }
    }
}
