using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Quill.Core.Diagnostics;

namespace Quill.App;

public static class Program
{
    [STAThread]
    private static void Main()
    {
        StartCrashLog();
        WinRT.ComWrappersSupport.InitializeComWrappers();
        Application.Start(p =>
        {
            var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
            SynchronizationContext.SetSynchronizationContext(context);
            _ = new App();
        });
    }

    /// <summary>
    /// Before anything else can fail: point the crash log at %LOCALAPPDATA%\Quill\logs (or QUILL_DATA\logs) and catch
    /// errors from background threads and tasks. UI thread errors are caught in <see cref="App"/>. Reports stay on this
    /// PC; Settings → Crash logs shows them.
    /// </summary>
    private static void StartCrashLog()
    {
        if (Environment.GetEnvironmentVariable("QUILL_DATA") is { Length: > 0 } custom)
            CrashLog.Folder = Path.Combine(custom, CrashLog.FolderName);
        try { CrashLog.AppVersion = Services.UpdateChecker.VersionLabel; }
        catch { /* "Developer build" */ }

        // Last chance: Quill is closing. Write the report synchronously so it's on disk before the process ends.
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            CrashLog.WriteCrash(e.ExceptionObject as Exception, e.IsTerminating ? "App (background thread)" : "App", fatal: e.IsTerminating);

        // A Task that failed and nobody awaited. It doesn't close Quill, but it's a bug worth seeing.
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            CrashLog.WriteCrash(e.Exception, "Background task", fatal: false);
            e.SetObserved();
        };
    }
}
