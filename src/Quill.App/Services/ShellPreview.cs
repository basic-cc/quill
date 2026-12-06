using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Win32;

namespace Quill.App.Services;

/// <summary>
/// Registers the File Explorer thumbnail and preview handler (src/Quill.Shell) for the current user, at every launch.
/// The DLL is registered from a copy in <c>%LOCALAPPDATA%\Quill\Shell\&lt;hash&gt;</c>, because Explorer keeps it
/// loaded and would otherwise lock the install folder during updates. Per-user keys only; the uninstaller removes them.
/// </summary>
public static class ShellPreview
{
    public const string ThumbnailClsid = "{0C9290E4-9375-405C-BA3C-172EC08A2E3C}";
    public const string PreviewClsid = "{1D093725-E966-49D5-A38B-D06031DFAD07}";
    private const string ThumbnailHandlerKey = "{E357FCCD-A995-4576-B01F-234630154E96}"; // IThumbnailProvider
    private const string PreviewHandlerKey = "{8895B1C6-B41F-4C1C-A562-0D564250836F}";   // IPreviewHandler
    private const string PrevhostAppId = "{6D2B5079-2F0B-48DD-AB7F-97CEC514D30B}";      // Windows' preview handler host
    private const string Extension = ".quillnote";
    private const string LegacyExtension = ".quill"; // pages before 1.0; another app uses it too, so let it go

    /// <summary>Registers (or refreshes) the handlers. Never throws; problems go to the log.</summary>
    public static void Register(Action<string> log)
    {
        try
        {
            var arch = RuntimeInformation.OSArchitecture switch
            {
                Architecture.X64 => "x64",
                Architecture.Arm64 => "arm64",
                _ => null,
            };
            if (arch is null) return;
            var source = Path.Combine(AppContext.BaseDirectory, $"QuillShell-{arch}.dll");
            if (!File.Exists(source))
            {
                log($"Explorer previews: {Path.GetFileName(source)} not found, skipping.");
                return;
            }

            var dll = Stage(source);
            var changed = false;
            changed |= SetClass(ThumbnailClsid, "Quill thumbnail handler", dll, preview: false);
            changed |= SetClass(PreviewClsid, "Quill preview handler", dll, preview: true);
            changed |= Set($@"Software\Classes\{Extension}\ShellEx\{ThumbnailHandlerKey}", null, ThumbnailClsid);
            changed |= Set($@"Software\Classes\{Extension}\ShellEx\{PreviewHandlerKey}", null, PreviewClsid);
            changed |= Set(@"Software\Microsoft\Windows\CurrentVersion\PreviewHandlers", PreviewClsid, "Quill preview handler");
            changed |= RemoveIfOurs($@"Software\Classes\{LegacyExtension}\ShellEx\{ThumbnailHandlerKey}", ThumbnailClsid);
            changed |= RemoveIfOurs($@"Software\Classes\{LegacyExtension}\ShellEx\{PreviewHandlerKey}", PreviewClsid);
            if (changed)
            {
                SHChangeNotify(SHCNE_ASSOCCHANGED, SHCNF_IDLIST, IntPtr.Zero, IntPtr.Zero);
                log($"Explorer previews registered ({dll}).");
            }
            CleanUp(Path.GetDirectoryName(dll)!);
        }
        catch (Exception ex)
        {
            log("Explorer previews: couldn't register: " + ex.Message);
        }
    }

    private static string ShellRoot =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Quill", "Shell");

    /// <summary>Copies the DLL to a folder named after its content hash (once) and returns the copy's path.</summary>
    private static string Stage(string source)
    {
        string hash;
        using (var stream = File.OpenRead(source))
            hash = Convert.ToHexString(SHA256.HashData(stream))[..16].ToLowerInvariant();
        var dir = Path.Combine(ShellRoot, hash);
        var target = Path.Combine(dir, Path.GetFileName(source));
        if (File.Exists(target)) return target;
        Directory.CreateDirectory(dir);
        var tmp = target + ".tmp";
        File.Copy(source, tmp, overwrite: true);
        File.Move(tmp, target, overwrite: true);
        return target;
    }

    /// <summary>Deletes folders of older versions. Ones Explorer still has loaded are left for next time.</summary>
    private static void CleanUp(string current)
    {
        foreach (var dir in Directory.EnumerateDirectories(ShellRoot))
        {
            if (string.Equals(dir, current, StringComparison.OrdinalIgnoreCase)) continue;
            try { Directory.Delete(dir, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static bool SetClass(string clsid, string name, string dll, bool preview)
    {
        var key = $@"Software\Classes\CLSID\{clsid}";
        var changed = Set(key, null, name);
        changed |= Set(key + @"\InprocServer32", null, dll);
        changed |= Set(key + @"\InprocServer32", "ThreadingModel", "Apartment");
        if (preview)
        {
            changed |= Set(key, "DisplayName", name);
            changed |= Set(key, "AppID", PrevhostAppId);
        }
        return changed;
    }

    /// <summary>Writes a string value under HKCU if it differs. Returns true if it changed.</summary>
    private static bool Set(string subkey, string? name, string value)
    {
        using var key = Registry.CurrentUser.CreateSubKey(subkey, writable: true)
            ?? throw new IOException($"Couldn't open HKCU\\{subkey}.");
        if (key.GetValue(name) is string current && string.Equals(current, value, StringComparison.OrdinalIgnoreCase)) return false;
        key.SetValue(name, value, RegistryValueKind.String);
        return true;
    }

    /// <summary>Deletes a key Quill wrote earlier, only if it still points at Quill's handler. Returns true if deleted.</summary>
    private static bool RemoveIfOurs(string subkey, string clsid)
    {
        using (var key = Registry.CurrentUser.OpenSubKey(subkey))
        {
            if (key?.GetValue(null) is not string value || !string.Equals(value, clsid, StringComparison.OrdinalIgnoreCase)) return false;
        }
        Registry.CurrentUser.DeleteSubKeyTree(subkey, throwOnMissingSubKey: false);
        return true;
    }

    private const int SHCNE_ASSOCCHANGED = 0x08000000;
    private const uint SHCNF_IDLIST = 0;

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);
}
