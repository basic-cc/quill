# Development

## Layout

```
src/Quill.Core     Models, folder/file store + SQLite full-text search, ink geometry, PDF/Markdown export,
                   Markdown import, backups. Plain .NET 10, no Windows dependencies, unit tested.
src/Quill.App      WinUI 3 app. UI written in C# (no .xaml pages).
  Editor/          PageEditor (block stream + pen routing), text, ink, image and divider blocks
  Ink/             Toolbar, tool state, Win2D renderer, undo stack, handwriting recognition
  Services/        Dialogs and pickers, PDF import, update check
tests/             xUnit tests for Quill.Core
scripts/           Updater for CI builds (see below)
```

`dotnet test tests/Quill.Core.Tests` runs on any OS. `dotnet build src/Quill.App` also compiles on Linux and macOS as a type check; the app only runs on Windows.

## CI

- **Build** (`.github/workflows/build.yml`) runs on every push and PR: core tests, then a self-contained folder build for x64 and ARM64, uploaded as workflow artifacts.
- **Release** (`.github/workflows/release.yml`) runs on `v*` tags. It publishes `Quill-x64.exe` and `Quill-ARM64.exe` as single-file, self-contained builds, smoke-tests the x64 exe by launching it, and attaches both plus `SHA256SUMS.txt` to a GitHub Release.

## Cutting a release

```powershell
git tag v0.2.0
git push origin v0.2.0
```

The README download links point at `releases/latest/download/...`, so they always resolve to the newest release.

## Why single-file exe

Quill ships unpackaged and self-contained (`WindowsPackageType=None`, `WindowsAppSDKSelfContained=true`), so the .NET runtime and Windows App SDK travel with it. `PublishSingleFile` with `IncludeNativeLibrariesForSelfExtract` bundles everything, including the WinUI and Win2D native DLLs, into one exe.

Tradeoffs:

- On first launch of a new version the bundle extracts native files to `%TEMP%\.net\`. Later launches reuse them.
- The exe is unsigned, so SmartScreen warns until it builds reputation or is code-signed.
- No Start menu entry or uninstaller. An MSIX package would add those, but MSIX needs a trusted signing certificate to install cleanly, which is a worse first-run experience than one SmartScreen prompt.

## CI-build updater (`scripts/update-quill.ps1`)

Installs the newest successful `main` build from GitHub Actions to `%LOCALAPPDATA%\Programs\Quill` and keeps it updated (optionally at every sign-in). It uses the GitHub CLI, because Actions artifacts need a signed-in download even on public repos.

```powershell
winget install --id GitHub.cli
gh auth login
gh api repos/basic-cc/quill/contents/scripts/update-quill.ps1 -H "Accept: application/vnd.github.raw" > "$env:TEMP\update-quill.ps1"
powershell -ExecutionPolicy Bypass -File "$env:TEMP\update-quill.ps1" -RegisterAtSignIn
```

`-UnregisterAtSignIn` removes the sign-in task. `-Force` reinstalls. `-NoLaunch` skips starting Quill. Builds installed this way also show an in-app *Update available* prompt.
