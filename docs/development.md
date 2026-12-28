# Development

## Layout

```
src/Quill.Core     Models, folder/file store + SQLite full-text search, ink geometry, PDF/Markdown export,
                   Markdown import, backups. Plain .NET 10, no Windows dependencies, unit tested.
src/Quill.App      WinUI 3 app. UI written in C# (no .xaml pages).
  Home/            Home page: widget board (drag to reorder) and the statistics, recent notes, changelog and feedback widgets
  Editor/          PageEditor (block stream + pen routing), formatting bar, rich text, ink, image and divider blocks
  Ink/             Toolbar, tool state, Win2D renderer, undo stack, handwriting recognition
  Onboarding/      The tour: overlay (dim, ring, card), one small time-driven animation per step. The steps are in MainWindow.TourSteps
  Services/        Dialogs and pickers, PDF import, update check, Explorer preview registration
src/Quill.Shell    File Explorer thumbnail + preview pane handler for .quillnote files (native C++ DLL, see below)
tests/             xUnit tests for Quill.Core
CHANGELOG.md       User-facing release notes, embedded in the app and shown on Home. Add an entry with each change people will notice.
scripts/           Updater for CI builds (see below), Explorer extension build and test
```

`dotnet test tests/Quill.Core.Tests` runs on any OS. `dotnet build src/Quill.App` also compiles on Linux and macOS as a type check; the app only runs on Windows.

Release build, same as CI:

```powershell
dotnet publish src/Quill.App -c Release -p:Platform=x64 -p:SelfContained=true -o out/x64
iscc /DArch=x64 installer\quill.iss     # Inno Setup 6, writes dist\Quill-Setup-x64.exe
```

## Crash logs

`Quill.Core/Diagnostics/CrashLog.cs` writes the app log and crash reports to `%LOCALAPPDATA%\Quill\logs` (`QUILL_DATA\logs`
when set). `Program.StartCrashLog` hooks `AppDomain.UnhandledException` (fatal, written synchronously before the process
ends) and `TaskScheduler.UnobservedTaskException`; `App` hooks `Application.UnhandledException` for the UI thread and
keeps running. `App.Log` goes to the same `quill.log`. Settings → Crash logs (`Controls/CrashLogViewer.cs`) views,
copies and clears them. Never log note text: error types, messages and stack traces only.

## CI

- **Build** (`.github/workflows/build.yml`) runs on every push and PR: core tests, then a self-contained folder build for x64 and ARM64, uploaded as workflow artifacts.
- **Release** (`.github/workflows/release.yml`) runs on `v*` tags. It publishes self-contained x64 and ARM64 builds, wraps each in an Inno Setup installer (`installer/quill.iss`) and a portable zip, smoke-tests the x64 installer by installing, launching and uninstalling, and attaches everything plus `SHA256SUMS.txt` to a GitHub Release.

## File Explorer thumbnails and preview pane

Every save stores a small PNG of the top of the page in the `.quillnote` file (`"preview"`, right after the header;
drawn by `Quill.Core/Export/PagePreview.cs` with SkiaSharp). `src/Quill.Shell` is a tiny native DLL with two COM
classes, an `IThumbnailProvider` (Large icons, Details pane) and an `IPreviewHandler` (preview pane, Alt+P). Both
only find that base64 string, decode it with WIC and show it, so they never need to understand the page format.

- Build: `pwsh scripts/build-shell.ps1` (Visual Studio C++ tools incl. ARM64, and CMake) puts `QuillShell-x64.dll`
  and `QuillShell-arm64.dll` in `src/Quill.Shell/out`; the app build copies both next to `Quill.exe`. CI does this
  before publishing. Without them Quill builds and runs normally, Explorer just shows the plain icon.
- Registration: at each launch Quill copies the DLL matching Windows' architecture to
  `%LOCALAPPDATA%\Quill\Shell\<hash>\` and registers it under `HKCU` (`Services/ShellPreview.cs`). The copy keeps the
  install folder unlocked for updates, since Explorer holds the DLL open. The uninstaller removes the keys.
- Older notes: after startup Quill adds a preview to page files that lack one, keeping their modified time. It skips
  OneDrive online-only files so they aren't downloaded.
- CI: `scripts/test-explorer-preview.ps1` (after the launch test) asks Windows for a thumbnail of the welcome page,
  checks it has content, and runs the preview pane handler.

Explorer caches thumbnails. If an old one sticks, run Disk Cleanup → Thumbnails, or restart Explorer.

## Feedback email

The Home page's **Submit feedback** posts to a free [Formspree](https://formspree.io) form, which emails it to the address
set up in the Formspree account. That address is never in the app or this repo; only the form id is, in
`src/Quill.App/Quill.App.csproj`. Set the `QUILL_FEEDBACK_FORM_ID` environment variable (or the repository secret of the
same name in CI) to point a build at a different form.

## App icon

`src/Quill.App/Assets/Quill.ico` holds 16, 20, 24, 32, 40, 48, 64, 96, 128 and 256 px frames (BMP below 256, PNG at 256).
It is embedded in `Quill.exe` (`ApplicationIcon`), set on the window at launch (title bar, taskbar, Alt+Tab), used by
the installer (`SetupIconFile`) and by the Start menu shortcuts from the installer and the updater. To change it, edit
`Quill.svg`, export the sizes and run `python scripts/build-icon.py <folder of Quill-<size>.png>`; that also refreshes
`docs/assets/icon.png` for the README and `docs/assets/icon-96.png` for the website.

The installer wizard shows the logo too: `installer/wizard-large-*.bmp` (Finished page panel) and
`installer/wizard-small-*.bmp` (top-right on the other pages), one per DPI scale. After changing `Quill-512.png`, rerun
`python scripts/build-installer-images.py`.

If Windows still shows an old or blank icon after an update, that's its icon cache: restart Explorer or sign out and in.

## Cutting a release

1. Write `.github/release-notes/<tag>.md`. The website shows the first six `**Bold title**` lines under `## What's new`, each with
   the first sentence of its first bullet. For a small release with fewer than three of those, it shows the notes' first sentence
   instead, above what the last bigger release brought.
2. Condense the entries since the last release in `CHANGELOG.md` into one `## date · v1.2.0` entry, and put new features in the README's
   highlights.
3. In `docs/index.html`, update the built-in release section and its `data-version`. It shows when GitHub can't be reached, and
   while the new release is still being built.
4. Merge that, then tag it straight away:

```powershell
git tag v1.2.0
git push origin v1.2.0
```

The download links in the README and on the website point at `releases/latest/download/...`, so they always resolve to the
newest release. The website also reads the version, date and highlights from GitHub each time it loads.

The website's fonts are in `docs/assets/fonts`, cut down by `scripts/build-site-fonts.py` to the weights the page uses. To use
another weight, change it in the script and in the `@font-face` rules. `docs/assets/social-card.jpg` (1200 × 630) is the picture
shown when someone shares the site's link.

## Download counts

`docs/downloads.html` (<https://basic-cc.github.io/quill/downloads.html>) shows total downloads across every release, by release and
by file. It reads GitHub's own counters each time it loads, so past and future releases are included with no upkeep. It
isn't linked from the site, but anyone with the address can open it. Checksums and CI builds aren't counted, someone who
downloads twice counts twice, and deleting a release (or replacing its files) loses its count.

GitHub keeps no history, so `.github/workflows/download-stats.yml` adds the total to `downloads.csv` on the `download-stats`
branch once a day, and the page draws its trend chart from that. Don't delete that branch: the history can't be rebuilt.
GitHub pauses scheduled workflows after 60 days without activity in the repo; if the chart stops getting daily counts,
turn it back on under Actions > Download stats.

## Why an installer, not a single-file exe

Quill ships unpackaged and self-contained (`WindowsPackageType=None`, `WindowsAppSDKSelfContained=true`), so the .NET runtime and Windows App SDK travel with it. That output is a folder of about 200 files.

`PublishSingleFile` does produce one exe, but WinUI 3 resolves its `.pri` resource files next to the exe. In a single-file bundle they are not there, and the app crashes in `Microsoft.UI.Xaml.dll` (0xC000027B) on launch. CI reproduced this.

So the download is a single installer exe instead:

- Per-user install to `%LOCALAPPDATA%\Programs\Quill`. No admin prompt.
- Start menu entry, uninstaller in Settings → Apps, upgrades in place.
- Unsigned, so SmartScreen warns once. Code signing removes that.

MSIX would also work but needs a trusted signing certificate to install without friction. The portable zip covers people who want no installer at all.

## CI-build updater (`scripts/update-quill.ps1`)

Installs the newest successful `main` build from GitHub Actions to `%LOCALAPPDATA%\Programs\Quill` (same folder as the installer) and keeps it updated (optionally at every sign-in). It uses the GitHub CLI, because Actions artifacts need a signed-in download even on public repos.

```powershell
winget install --id GitHub.cli
gh auth login
gh api repos/basic-cc/quill/contents/scripts/update-quill.ps1 -H "Accept: application/vnd.github.raw" > "$env:TEMP\update-quill.ps1"
powershell -ExecutionPolicy Bypass -File "$env:TEMP\update-quill.ps1" -RegisterAtSignIn
```

`-UnregisterAtSignIn` removes the sign-in task. `-Force` reinstalls. `-NoLaunch` skips starting Quill. Builds installed this way also show an in-app *Update available* prompt.
