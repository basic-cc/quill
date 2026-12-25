using System.Runtime.InteropServices;

namespace Quill.App.Services;

/// <summary>
/// Whether Quill is running from its Microsoft Store (MSIX) package. The Store updates the app itself and registers the
/// Explorer handlers from the package manifest, so a packaged Quill skips its own update check and HKCU registration.
/// </summary>
public static class AppPackage
{
    private const int APPMODEL_ERROR_NO_PACKAGE = 15700;

    /// <summary>True when running from an MSIX package (the Microsoft Store build).</summary>
    public static bool IsPackaged { get; } = DetectPackaged();

    /// <summary>The package version as "1.2.3" (Store builds), else null.</summary>
    public static string? Version { get; } = ReadVersion();

    private static bool DetectPackaged()
    {
        try
        {
            uint length = 0;
            return GetCurrentPackageFullName(ref length, null) != APPMODEL_ERROR_NO_PACKAGE;
        }
        catch (EntryPointNotFoundException) { return false; }
    }

    private static string? ReadVersion()
    {
        if (!IsPackaged) return null;
        try
        {
            var v = Windows.ApplicationModel.Package.Current.Id.Version;
            return $"{v.Major}.{v.Minor}.{v.Build}";
        }
        catch (Exception) { return null; }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetCurrentPackageFullName(ref uint packageFullNameLength, char[]? packageFullName);
}
