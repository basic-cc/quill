using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;

namespace Quill.App.Services;

/// <summary>Small helpers for dialogs and file pickers in an unpackaged WinUI app.</summary>
public sealed class Dialogs
{
    private readonly Window _window;

    public Dialogs(Window window) => _window = window;

    private nint Hwnd => WinRT.Interop.WindowNative.GetWindowHandle(_window);
    private XamlRoot Root => _window.Content.XamlRoot;

    /// <summary>Dialogs don't inherit the window's theme (they'd follow the Windows setting), so pass it on.</summary>
    private ElementTheme Theme => (_window.Content as FrameworkElement)?.ActualTheme ?? ElementTheme.Default;

    private static bool _open;

    /// <summary>
    /// Shows a dialog, or does nothing (as if it was cancelled) when one is open already: WinUI allows one at a time and
    /// throws for a second, which a fast double press on a menu item or button could ask for.
    /// </summary>
    public static async Task<ContentDialogResult> ShowOneAsync(ContentDialog dialog)
    {
        if (_open) return ContentDialogResult.None;
        _open = true;
        try { return await dialog.ShowAsync(); }
        finally { _open = false; }
    }

    public async Task<string?> PromptAsync(string title, string initial, string primary = "OK", string placeholder = "")
    {
        var box = new TextBox { Text = initial, PlaceholderText = placeholder, MinWidth = 320 };
        box.SelectAll();
        var dlg = new ContentDialog
        {
            Title = title, Content = box, PrimaryButtonText = primary, CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary, XamlRoot = Root,
        };
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Windows.System.VirtualKey.Enter) { dlg.Hide(); box.Tag = "enter"; }
        };
        dlg.RequestedTheme = Theme;
        var result = await ShowOneAsync(dlg);
        if (result == ContentDialogResult.Primary || Equals(box.Tag, "enter"))
            return box.Text.Trim();
        return null;
    }

    public async Task<bool> ConfirmAsync(string title, string message, string primary)
    {
        var dlg = new ContentDialog
        {
            Title = title, Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, MaxWidth = 420 },
            PrimaryButtonText = primary, CloseButtonText = "Cancel", DefaultButton = ContentDialogButton.Close, XamlRoot = Root,
        };
        dlg.RequestedTheme = Theme;
        return await ShowOneAsync(dlg) == ContentDialogResult.Primary;
    }

    public async Task<ContentDialogResult> ShowAsync(ContentDialog dialog)
    {
        dialog.XamlRoot = Root;
        dialog.RequestedTheme = Theme;
        return await ShowOneAsync(dialog);
    }

    public async Task<string?> PickSaveFileAsync(string suggestedName, string typeName, string extension)
    {
        var picker = new FileSavePicker { SuggestedFileName = suggestedName, SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
        picker.FileTypeChoices.Add(typeName, new List<string> { extension });
        WinRT.Interop.InitializeWithWindow.Initialize(picker, Hwnd);
        var file = await picker.PickSaveFileAsync();
        return file?.Path;
    }

    public async Task<IReadOnlyList<string>> PickOpenFilesAsync(bool multiple, params string[] extensions)
    {
        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary, ViewMode = PickerViewMode.List };
        foreach (var e in extensions) picker.FileTypeFilter.Add(e);
        WinRT.Interop.InitializeWithWindow.Initialize(picker, Hwnd);
        if (multiple)
        {
            var files = await picker.PickMultipleFilesAsync();
            return files?.Select(f => f.Path).ToList() ?? new List<string>();
        }
        var file = await picker.PickSingleFileAsync();
        return file is null ? Array.Empty<string>() : new[] { file.Path };
    }

    public async Task<string?> PickFolderAsync()
    {
        var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
        picker.FileTypeFilter.Add("*");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, Hwnd);
        var folder = await picker.PickSingleFolderAsync();
        return folder?.Path;
    }
}
