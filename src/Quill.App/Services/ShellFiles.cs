using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Quill.App.Services;

/// <summary>File Explorer helpers: Recycle Bin deletes and "Open file location".</summary>
public static class ShellFiles
{
    /// <summary>Moves a file or folder to the Recycle Bin. Throws if Windows refuses.</summary>
    public static void MoveToRecycleBin(string path, bool isDirectory)
    {
        if (isDirectory ? !Directory.Exists(path) : !File.Exists(path)) return;
        var op = new SHFILEOPSTRUCT
        {
            wFunc = FO_DELETE,
            pFrom = Path.GetFullPath(path) + "\0\0",
            fFlags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI,
        };
        var result = SHFileOperation(ref op);
        if (result != 0 || op.fAnyOperationsAborted)
            throw new IOException($"Windows couldn't move \"{Path.GetFileName(path)}\" to the Recycle Bin (error {result}).");
    }

    /// <summary>
    /// Opens File Explorer at the item: a page file is shown selected in its folder; a notebook or folder opens
    /// with its contents showing.
    /// </summary>
    public static void OpenLocation(string path)
    {
        if (File.Exists(path))
            Process.Start(new ProcessStartInfo { FileName = "explorer.exe", Arguments = $"/select,\"{path}\"", UseShellExecute = true });
        else if (Directory.Exists(path))
            Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true, Verb = "open" });
        else
            throw new FileNotFoundException("It isn't on disk any more.", path);
    }

    private const uint FO_DELETE = 3;
    private const ushort FOF_SILENT = 0x0004;
    private const ushort FOF_NOCONFIRMATION = 0x0010;
    private const ushort FOF_ALLOWUNDO = 0x0040;
    private const ushort FOF_NOERRORUI = 0x0400;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEOPSTRUCT
    {
        public nint hwnd;
        public uint wFunc;
        [MarshalAs(UnmanagedType.LPWStr)] public string pFrom;
        [MarshalAs(UnmanagedType.LPWStr)] public string? pTo;
        public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
        public nint hNameMappings;
        [MarshalAs(UnmanagedType.LPWStr)] public string? lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation(ref SHFILEOPSTRUCT lpFileOp);
}
