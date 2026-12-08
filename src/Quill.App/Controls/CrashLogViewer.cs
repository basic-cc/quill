using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Quill.App.Services;
using Quill.Core.Diagnostics;
using Windows.ApplicationModel.DataTransfer;

namespace Quill.App.Controls;

/// <summary>
/// Settings → Crash logs → View: a list of saved crash reports (and the app log) on the left, the selected one on the
/// right, with Copy (for pasting into a bug report) and Open folder. Everything is read from local files.
/// </summary>
public static class CrashLogViewer
{
    public static async Task ShowAsync(Dialogs dialogs, Action<string, InfoBarSeverity> message)
    {
        var entries = CrashLog.List();

        var list = new ListView { SelectionMode = ListViewSelectionMode.Single, Width = 250 };
        foreach (var e in entries)
            list.Items.Add(Item(e.Time.ToString("ddd d MMM yyyy, h:mm:ss tt"),
                (e.Fatal ? "Quill closed · " : "") + (e.Error.Length > 0 ? e.Error : e.FileName), e.Path));
        if (File.Exists(CrashLog.LogPath))
            list.Items.Add(Item("App log", CrashLog.LogFileName + " · recent activity and handled errors", CrashLog.LogPath));

        var text = new TextBox
        {
            IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap,
            FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 12,
            HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch,
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(text, ScrollBarVisibility.Auto);
        ScrollViewer.SetVerticalScrollBarVisibility(text, ScrollBarVisibility.Auto);

        var grid = new Grid { ColumnSpacing = 12, Height = 460 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.Children.Add(list);
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        var note = new TextBlock
        {
            Text = $"Saved on this PC in {CrashLog.Folder}. Nothing is sent anywhere. Logs hold error details, never the text of your notes.",
            TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = Palette.Get("TextFillColorSecondaryBrush"),
        };
        var content = new StackPanel { Spacing = 10 };
        content.Children.Add(note);
        if (list.Items.Count == 0)
            content.Children.Add(new TextBlock { Text = "No crashes recorded. If Quill ever runs into an error, its report shows up here.", TextWrapping = TextWrapping.Wrap });
        else
            content.Children.Add(grid);

        var dlg = new ContentDialog
        {
            Title = "Crash logs",
            Content = content,
            PrimaryButtonText = list.Items.Count > 0 ? "Copy" : "",
            SecondaryButtonText = "Open folder",
            CloseButtonText = "Close",
            DefaultButton = ContentDialogButton.Close,
        };
        dlg.Resources["ContentDialogMaxWidth"] = 1000.0;
        dlg.Resources["ContentDialogMaxHeight"] = 900.0;

        list.SelectionChanged += (_, _) =>
        {
            if (list.SelectedItem is ListViewItem { Tag: string path })
            {
                text.Text = CrashLog.Read(path);
                dlg.PrimaryButtonText = path == CrashLog.LogPath ? "Copy log" : "Copy report";
            }
        };
        if (list.Items.Count > 0) list.SelectedIndex = 0;

        // Both buttons keep the dialog open, so you can copy more than one report.
        dlg.PrimaryButtonClick += (_, args) =>
        {
            args.Cancel = true;
            if (string.IsNullOrEmpty(text.Text)) return;
            try
            {
                var pkg = new DataPackage();
                pkg.SetText(text.Text);
                Clipboard.SetContent(pkg);
                dlg.PrimaryButtonText = "Copied";
            }
            catch (Exception ex) { App.Log("Copying a crash log failed: " + ex.Message); }
        };
        dlg.SecondaryButtonClick += (_, args) =>
        {
            args.Cancel = true;
            try
            {
                Directory.CreateDirectory(CrashLog.Folder);
                var selected = (list.SelectedItem as ListViewItem)?.Tag as string;
                ShellFiles.OpenLocation(selected is not null && File.Exists(selected) ? selected : CrashLog.Folder);
            }
            catch (Exception ex) { message("Couldn't open the logs folder: " + ex.Message, InfoBarSeverity.Error); }
        };

        await dialogs.ShowAsync(dlg);
    }

    private static ListViewItem Item(string title, string detail, string path)
    {
        var panel = new StackPanel { Padding = new Thickness(0, 6, 0, 6) };
        panel.Children.Add(new TextBlock { Text = title, TextTrimming = TextTrimming.CharacterEllipsis });
        panel.Children.Add(new TextBlock
        {
            Text = detail, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 2, TextWrapping = TextWrapping.Wrap,
            Foreground = Palette.Get("TextFillColorSecondaryBrush"),
        });
        var item = new ListViewItem { Content = panel, Tag = path };
        ToolTipService.SetToolTip(item, detail);
        return item;
    }
}
