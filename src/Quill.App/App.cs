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

        Library = new Library(Environment.GetEnvironmentVariable("QUILL_DATA") is { Length: > 0 } custom ? custom : Library.DefaultRoot);
        Backups = new BackupService(Library);

        Window = new MainWindow();
        try { Window.AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "Quill.ico")); }
        catch (Exception ex) { Log("Couldn't set window icon: " + ex.Message); }
        Window.Activate();
    }

    public static void Log(string message)
    {
        try
        {
            var path = Path.Combine(Library?.RootPath ?? Path.GetTempPath(), "quill.log");
            File.AppendAllText(path, $"{DateTime.Now:O} {message}{Environment.NewLine}");
        }
        catch { /* logging must never throw */ }
    }

    public IXamlType GetXamlType(Type type) => _metadata.GetXamlType(type);
    public IXamlType GetXamlType(string fullName) => _metadata.GetXamlType(fullName);
    public XmlnsDefinition[] GetXmlnsDefinitions() => _metadata.GetXmlnsDefinitions();
}
