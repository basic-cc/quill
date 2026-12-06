# CI check for the File Explorer extension (src/Quill.Shell). Run after Quill has been launched once, which
# registers the extension and saves the welcome page (with its preview picture) into $DataDir.
#   1. The per-user registration exists and points at a DLL that exists.
#   2. Windows' own thumbnail API (the one Explorer uses) returns a real picture for a .quillnote file.
#   3. The preview pane handler loads the file and creates its window.
param([Parameter(Mandatory)][string]$DataDir)
$ErrorActionPreference = 'Stop'

$thumbKey = 'HKCU:\Software\Classes\.quillnote\ShellEx\{E357FCCD-A995-4576-B01F-234630154E96}'
$previewKey = 'HKCU:\Software\Classes\.quillnote\ShellEx\{8895B1C6-B41F-4C1C-A562-0D564250836F}'
foreach ($k in $thumbKey, $previewKey) {
    if (-not (Test-Path $k)) { throw "Explorer extension not registered: $k is missing." }
}
$clsid = (Get-ItemProperty $thumbKey).'(default)'
$dll = (Get-ItemProperty "HKCU:\Software\Classes\CLSID\$clsid\InprocServer32").'(default)'
if (-not (Test-Path $dll)) { throw "Registered DLL not found: $dll" }
Write-Host "Registered: $dll"

# GitHub's Windows runners run elevated, and COM ignores per-user (HKCU) class registrations in elevated processes
# (a guard against elevation hijacks). Explorer runs unelevated on a normal desktop, where HKCU is what counts. So to
# exercise the handlers here, mirror the same keys into HKLM for the duration of the test.
$elevated = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
$mirrored = @()
if ($elevated) {
    $previewClsidForMirror = (Get-ItemProperty $previewKey).'(default)'
    foreach ($sub in "Software\Classes\CLSID\$clsid", "Software\Classes\CLSID\$previewClsidForMirror",
                     'Software\Classes\.quillnote\ShellEx\{E357FCCD-A995-4576-B01F-234630154E96}',
                     'Software\Classes\.quillnote\ShellEx\{8895B1C6-B41F-4C1C-A562-0D564250836F}') {
        if (Test-Path "HKLM:\$sub") { continue }
        & reg.exe copy "HKCU\$sub" "HKLM\$sub" /s /f | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "Couldn't mirror $sub to HKLM" }
        $mirrored += $sub
    }
    Write-Host "Elevated runner: mirrored $($mirrored.Count) per-user keys to HKLM for this test."
}

try {
$page = Get-ChildItem $DataDir -Recurse -Filter *.quillnote | Where-Object { $_.Extension -eq '.quillnote' } | Select-Object -First 1
if (-not $page) { throw "No .quillnote file found in $DataDir" }
$head = [IO.File]::ReadAllText($page.FullName).Substring(0, [Math]::Min(4096, $page.Length))
if ($head -notmatch '"preview": "iVBOR') { throw "$($page.Name) has no preview picture." }
Write-Host "Page with preview: $($page.FullName)"

Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;

public static class QuillShellTest
{
    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory { [PreserveSig] int GetImage(SIZE size, int flags, out IntPtr bitmap); }

    [ComImport, Guid("b824b49d-22ac-4161-ac8a-9916e8fa3f7f"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IInitializeWithStream { [PreserveSig] int Initialize(IntPtr stream, uint mode); }

    [ComImport, Guid("8895b1c6-b41f-4c1c-a562-0d564250836f"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPreviewHandler
    {
        [PreserveSig] int SetWindow(IntPtr hwnd, ref RECT rect);
        [PreserveSig] int SetRect(ref RECT rect);
        [PreserveSig] int DoPreview();
        [PreserveSig] int Unload();
        [PreserveSig] int SetFocus();
        [PreserveSig] int QueryFocus(out IntPtr hwnd);
        [PreserveSig] int TranslateAccelerator(IntPtr msg);
    }

    [StructLayout(LayoutKind.Sequential)] private struct SIZE { public int cx, cy; }
    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int left, top, right, bottom; }
    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public int biSize, biWidth, biHeight; public short biPlanes, biBitCount;
        public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern void SHCreateItemFromParsingName(string path, IntPtr bc, [MarshalAs(UnmanagedType.LPStruct)] Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory factory);
    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern int SHCreateStreamOnFileEx(string file, uint mode, uint attributes, bool create, IntPtr template, out IntPtr stream);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] private static extern int GetDIBits(IntPtr dc, IntPtr bitmap, uint start, uint lines, byte[] bits, ref BITMAPINFOHEADER info, uint usage);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateWindowEx(int exStyle, string cls, string name, int style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string name);

    /// <summary>Asks Windows for the file's thumbnail (thumbnail handlers only, no icon fallback) and checks it has content.</summary>
    public static string Thumbnail(string path, int size)
    {
        IShellItemImageFactory factory;
        SHCreateItemFromParsingName(path, IntPtr.Zero, typeof(IShellItemImageFactory).GUID, out factory);
        IntPtr bmp;
        int hr = factory.GetImage(new SIZE { cx = size, cy = size }, 0x08 /* SIIGBF_THUMBNAILONLY */, out bmp);
        if (hr != 0) throw new Exception("No thumbnail: GetImage returned 0x" + hr.ToString("X8"));
        try
        {
            var info = new BITMAPINFOHEADER { biSize = Marshal.SizeOf(typeof(BITMAPINFOHEADER)) };
            IntPtr dc = GetDC(IntPtr.Zero);
            try
            {
                GetDIBits(dc, bmp, 0, 0, null, ref info, 0);
                int w = info.biWidth, h = Math.Abs(info.biHeight);
                info.biBitCount = 32; info.biCompression = 0; info.biHeight = -h;
                var bits = new byte[w * h * 4];
                if (GetDIBits(dc, bmp, 0, (uint)h, bits, ref info, 0) == 0) throw new Exception("GetDIBits failed");
                int dark = 0, light = 0;
                for (int i = 0; i < bits.Length; i += 4)
                {
                    int l = (bits[i] + bits[i + 1] + bits[i + 2]) / 3;
                    if (l < 110) dark++; else if (l > 235) light++;
                }
                if (dark == 0 || light == 0) throw new Exception("Thumbnail looks blank (" + dark + " dark, " + light + " light pixels)");
                return w + "x" + h + ", " + dark + " dark and " + light + " light pixels";
            }
            finally { ReleaseDC(IntPtr.Zero, dc); }
        }
        finally { DeleteObject(bmp); }
    }

    /// <summary>Runs the preview pane handler in-process on the file and checks that it shows its window.</summary>
    public static string Preview(string path, string clsid)
    {
        var type = Type.GetTypeFromCLSID(new Guid(clsid), true);
        object handler = Activator.CreateInstance(type);
        IntPtr host = CreateWindowEx(0, "STATIC", "host", 0, 0, 0, 400, 520, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        try
        {
            IntPtr stream;
            int hr = SHCreateStreamOnFileEx(path, 0x20 /* STGM_SHARE_DENY_WRITE */, 0, false, IntPtr.Zero, out stream);
            if (hr != 0) throw new Exception("Couldn't open the file: 0x" + hr.ToString("X8"));
            try
            {
                hr = ((IInitializeWithStream)handler).Initialize(stream, 0);
                if (hr != 0) throw new Exception("Initialize returned 0x" + hr.ToString("X8"));
            }
            finally { Marshal.Release(stream); }
            var preview = (IPreviewHandler)handler;
            var rect = new RECT { right = 400, bottom = 520 };
            hr = preview.SetWindow(host, ref rect);
            if (hr != 0) throw new Exception("SetWindow returned 0x" + hr.ToString("X8"));
            hr = preview.DoPreview();
            if (hr != 0) throw new Exception("DoPreview returned 0x" + hr.ToString("X8"));
            if (FindWindowEx(host, IntPtr.Zero, "QuillPreviewPane", null) == IntPtr.Zero) throw new Exception("Preview window not created");
            rect.right = 300; rect.bottom = 300;
            preview.SetRect(ref rect);
            preview.Unload();
            return "preview pane OK";
        }
        finally
        {
            DestroyWindow(host);
            Marshal.FinalReleaseComObject(handler);
        }
    }
}
'@

Write-Host ("Thumbnail 256: " + [QuillShellTest]::Thumbnail($page.FullName, 256))
Write-Host ("Thumbnail 96:  " + [QuillShellTest]::Thumbnail($page.FullName, 96))
$previewClsid = (Get-ItemProperty $previewKey).'(default)'
Write-Host ("Preview: " + [QuillShellTest]::Preview($page.FullName, $previewClsid))

# A file without a preview must fail cleanly (Explorer then shows the normal icon), not crash.
$plain = Join-Path $env:RUNNER_TEMP 'no-preview.quillnote'
Set-Content $plain '{ "format": "quill-page", "version": 1, "title": "x", "blocks": [] }' -NoNewline
try { [QuillShellTest]::Thumbnail($plain, 96) | Out-Null; throw 'Expected no thumbnail for a file without a preview.' }
catch { if ($_.Exception.Message -like 'Expected*') { throw } ; Write-Host "File without preview: no thumbnail, as expected." }
Write-Host 'Explorer extension OK.'
}
finally {
    foreach ($sub in $mirrored) { & reg.exe delete "HKLM\$sub" /f | Out-Null }
}
