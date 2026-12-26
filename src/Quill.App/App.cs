using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.XamlTypeInfo;
using Quill.Core;
using Quill.Core.Backup;
using Quill.Core.Diagnostics;
using Quill.Core.Storage;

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

    /// <summary>False when QUILL_DATA pins everything to one folder (tests).</summary>
    public static bool CanChangeNotesFolder { get; private set; }
    public static MainWindow? Window { get; private set; }

    public App()
    {
        UnhandledException += (_, e) =>
        {
            // Errors on the UI thread (event handlers, async void code). Quill keeps running; the report is saved so
            // it can be looked at in Settings → Crash logs.
            CrashLog.WriteCrash(e.Exception, "UI thread", fatal: false);
            e.Handled = true;
            Window?.ShowMessage($"Something went wrong: {e.Message.TrimEnd('.')}. A crash log was saved (Settings → Crash logs).", InfoBarSeverity.Error);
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
            Library = new Library(custom, Path.Combine(custom, Library.HiddenFolderName, "cache"), legacyPath: custom);
            // Not in Documents\Quill Backups: a test copy's backups there pushed out the real ones.
            Backups = new BackupService(Library, Path.Combine(custom, Library.HiddenFolderName, "backups"));
        }
        else
        {
            // The notes folder can be moved in Settings (e.g. into Google Drive); the choice is kept in the local data folder.
            CanChangeNotesFolder = true;
            Library = new Library(NotesFolder.Resolve(Library.DefaultDataPath, Library.DefaultRoot), Library.DefaultDataPath,
                legacyPath: Library.DefaultDataPath);
            Backups = new BackupService(Library);
        }
        Library.Store.Delete = Services.ShellFiles.MoveToRecycleBin;
        Library.Store.PreviewError = ex => Log("Page preview not drawn: " + ex.GetType().Name + ": " + ex.Message);

        Services.KeepDrawing.Start();
        Window = new MainWindow();
        try { Window.AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "Quill.ico")); }
        catch (Exception ex) { Log("Couldn't set window icon: " + ex.Message); }
        Window.Activate();
        StartExplorerPreviews();
    }

    /// <summary>
    /// After startup, in the background: register the File Explorer thumbnail/preview handler and give notes saved
    /// by older versions a preview picture. Neither can affect the app if it fails.
    /// </summary>
    private static void StartExplorerPreviews()
    {
        var library = Library;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(3));
                // The Store package registers the handlers from its manifest; HKCU writes from a package stay private to it.
                if (!Services.AppPackage.IsPackaged) Services.ShellPreview.Register(Log);
                var added = library.Store.AddMissingPreviews();
                if (added > 0) Log($"Added Explorer previews to {added} older page file(s).");
            }
            catch (Exception ex)
            {
                Log("Explorer previews stopped: " + ex.Message);
            }
        });
    }

    /// <summary>Adds a line to the app log (logs\quill.log, shown in Settings → Crash logs). Never throws.</summary>
    public static void Log(string message) => CrashLog.Log(message);

    public IXamlType GetXamlType(Type type) => _metadata.GetXamlType(type);
    public IXamlType GetXamlType(string fullName) => _metadata.GetXamlType(fullName);
    public XmlnsDefinition[] GetXmlnsDefinitions() => _metadata.GetXmlnsDefinitions();
}
