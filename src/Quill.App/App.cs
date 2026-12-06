using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.XamlTypeInfo;
using Quill.Core;
using Quill.Core.Backup;

namespace Quill.App;

/// <summary>
/// Application entry. The UI is written in C# rather than XAML pages, so this class also provides the
/// XAML metadata for the WinUI control library (normally generated from App.xaml).
/// </summary>
public sealed class App : Application, IXamlMetadataProvider
{
    private readonly XamlControlsXamlMetaDataProvider _metadata = new();

    public static Library Library { get; private set; } = null!;
    public static BackupService Backups { get; private set; } = null!;
    public static MainWindow? Window { get; private set; }

    public App()
    {
        UnhandledException += (_, e) =>
        {
            Log("Unhandled: " + e.Exception);
            e.Handled = true;
            Window?.ShowMessage("Something went wrong: " + e.Message, InfoBarSeverity.Error);
        };
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        Resources.MergedDictionaries.Add(new XamlControlsResources());
        // Light mode: grey fields, dropdowns and menus instead of white ones (dark mode keeps the Fluent defaults).
        Resources.ThemeDictionaries["Light"] = Palette.LightControlResources();

        // QUILL_DATA (for testing) puts everything in one folder. Otherwise notes go to Documents\Quill and settings and
        // the search index stay in %LOCALAPPDATA%\Quill, where older versions kept the database (migrated on first run).
        if (Environment.GetEnvironmentVariable("QUILL_DATA") is { Length: > 0 } custom)
        {
            _logFolder = custom;
            Library = new Library(custom, Path.Combine(custom, Library.HiddenFolderName, "cache"), legacyPath: custom);
        }
        else
            Library = new Library(Library.DefaultRoot, Library.DefaultDataPath, legacyPath: Library.DefaultDataPath);
        Library.Store.Delete = Services.ShellFiles.MoveToRecycleBin;
        Backups = new BackupService(Library);

        Window = new MainWindow();
        try { Window.AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "Quill.ico")); }
        catch (Exception ex) { Log("Couldn't set window icon: " + ex.Message); }
        Window.Activate();
    }

    private static string? _logFolder;

    public static void Log(string message)
    {
        try
        {
            var path = Path.Combine(_logFolder ?? Library?.DataPath ?? Path.GetTempPath(), "quill.log");
            File.AppendAllText(path, $"{DateTime.Now:O} {message}{Environment.NewLine}");
        }
        catch { /* logging must never throw */ }
    }

    public IXamlType GetXamlType(Type type) => _metadata.GetXamlType(type);
    public IXamlType GetXamlType(string fullName) => _metadata.GetXamlType(fullName);
    public XmlnsDefinition[] GetXmlnsDefinitions() => _metadata.GetXmlnsDefinitions();
}
