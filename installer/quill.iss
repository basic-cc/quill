; Inno Setup script for Quill. Built by .github/workflows/release.yml:
;   iscc /DAppVersion=1.2.3 /DArch=x64 /DSourceDir=..\out\x64 installer\quill.iss
; Per-user install, no admin prompt. Notes (Documents\Quill) and settings (%LOCALAPPDATA%\Quill) are never touched.

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef Arch
  #define Arch "x64"
#endif
#ifndef SourceDir
  #define SourceDir "..\out\" + Arch
#endif

[Setup]
AppId={{42E49A64-CF85-49FF-921B-43B1C191FCB3}
AppName=Quill
AppVersion={#AppVersion}
AppPublisher=basic-cc
AppPublisherURL=https://github.com/basic-cc/quill
DefaultDirName={localappdata}\Programs\Quill
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableReadyPage=yes
DisableWelcomePage=yes
PrivilegesRequired=lowest
SetupIconFile=..\src\Quill.App\Assets\Quill.ico
; Quill logo in the wizard, one image per DPI scale (regenerate with scripts\build-installer-images.py).
WizardImageFile=wizard-large-100.bmp,wizard-large-125.bmp,wizard-large-150.bmp,wizard-large-175.bmp,wizard-large-200.bmp,wizard-large-250.bmp
WizardSmallImageFile=wizard-small-100.bmp,wizard-small-125.bmp,wizard-small-150.bmp,wizard-small-175.bmp,wizard-small-200.bmp,wizard-small-250.bmp
UninstallDisplayIcon={app}\Quill.exe,0
UninstallDisplayName=Quill
OutputDir=..\dist
OutputBaseFilename=Quill-Setup-{#Arch}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no
MinVersion=10.0.17763
#if Arch == "ARM64"
ArchitecturesAllowed=arm64
ArchitecturesInstallIn64BitMode=arm64
#else
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
#endif

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[InstallDelete]
; Drop files from the previous version so stale DLLs never linger.
Type: filesandordirs; Name: "{app}\*"

[Registry]
; File Explorer thumbnails / preview pane (src/Quill.Shell). Quill registers these itself at launch, pointing at its
; copy of the DLL in %LOCALAPPDATA%\Quill\Shell; listed here only so the uninstaller removes them.
Root: HKCU; Subkey: "Software\Classes\CLSID\{{0C9290E4-9375-405C-BA3C-172EC08A2E3C}"; Flags: dontcreatekey uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\CLSID\{{1D093725-E966-49D5-A38B-D06031DFAD07}"; Flags: dontcreatekey uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\.quillnote\ShellEx\{{E357FCCD-A995-4576-B01F-234630154E96}"; Flags: dontcreatekey uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\.quillnote\ShellEx\{{8895B1C6-B41F-4C1C-A562-0D564250836F}"; Flags: dontcreatekey uninsdeletekey
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\PreviewHandlers"; ValueType: string; ValueName: "{{1D093725-E966-49D5-A38B-D06031DFAD07}"; ValueData: "Quill preview handler"; Flags: uninsdeletevalue

[UninstallDelete]
; The registered copy of the Explorer extension (settings in %LOCALAPPDATA%\Quill are kept).
Type: filesandordirs; Name: "{localappdata}\Quill\Shell"

[Icons]
Name: "{userprograms}\Quill"; Filename: "{app}\Quill.exe"; IconFilename: "{app}\Quill.exe"; IconIndex: 0
Name: "{userdesktop}\Quill"; Filename: "{app}\Quill.exe"; IconFilename: "{app}\Quill.exe"; IconIndex: 0; Tasks: desktopicon

[Tasks]
Name: "desktopicon"; Description: "Desktop shortcut"; Flags: unchecked

[Run]
Filename: "{app}\Quill.exe"; Description: "Launch Quill"; Flags: nowait postinstall skipifsilent
