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

[Icons]
Name: "{userprograms}\Quill"; Filename: "{app}\Quill.exe"; IconFilename: "{app}\Quill.exe"; IconIndex: 0
Name: "{userdesktop}\Quill"; Filename: "{app}\Quill.exe"; IconFilename: "{app}\Quill.exe"; IconIndex: 0; Tasks: desktopicon

[Tasks]
Name: "desktopicon"; Description: "Desktop shortcut"; Flags: unchecked

[Run]
Filename: "{app}\Quill.exe"; Description: "Launch Quill"; Flags: nowait postinstall skipifsilent
