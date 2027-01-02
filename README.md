<p><img src="docs/assets/icon.png" width="96" alt="Quill app icon"></p>

# Quill

**Actually good stylus and text hybrid notetaking.**

Type and handwrite conveniently. All local, finally on Windows.

[Website](https://basic-cc.github.io/quill/) · [Guide](docs/guide.md) · [Changelog](CHANGELOG.md)

## Install

Open Terminal and run:

```powershell
winget install quillnote
```

[winget](https://learn.microsoft.com/windows/package-manager/winget/) comes with Windows 11 and current Windows 10, and picks the right version for your PC. Needs Windows 10 1809 or later.

### Or download the installer

| | |
| --- | --- |
| **[Quill-Setup-x64.exe](https://github.com/basic-cc/quill/releases/latest/download/Quill-Setup-x64.exe)** | Intel / AMD. Most Surface Pro models. **Use this if unsure.** |
| [Quill-Setup-ARM64.exe](https://github.com/basic-cc/quill/releases/latest/download/Quill-Setup-ARM64.exe) | Snapdragon. Surface Pro 11 and later, Surface Laptop 7. |

Windows warns about the downloaded installer because it's unsigned: **More info → Run anyway.**
No installer wanted? Unzip [Quill-x64.zip](https://github.com/basic-cc/quill/releases/latest/download/Quill-x64.zip) or [Quill-ARM64.zip](https://github.com/basic-cc/quill/releases/latest/download/Quill-ARM64.zip) and run `Quill.exe`.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/assets/screenshot-dark.png">
  <img src="docs/assets/screenshot-light.png" alt="Quill: a Physics notebook open on the Heat engines page, with typed lines and a handwritten efficiency formula">
</picture>

## Highlights

- **Text and ink on the same page.** Type by default. When the pen touches the page, it writes: below a block, between blocks or over text.
- **Full pen support.** Pressure, eraser end, barrel button for straight lines. Fingers scroll, they don't scribble.
- **Searchable handwriting.** Lasso ink to convert it to text.
- **Rich blocks.** Headings, lists, checklists, code, LaTeX math and images, from the formatting bar, `/` or Markdown shortcuts. Drag to select across blocks.
- **PDF and Markdown.** Import either and export both. Write on PDF pages, resize them, add blank ones, and export just the pages you pick. Page view puts a note on separate sheets that match the PDF.
- **Quick to get around.** A floating sidebar opens your notebooks across the whole window, with a picture of every page. Or point at the left edge and scroll to flip through your pages.
- **Light.** Starts quickly and stays smooth on long pages.
- **Your notes are files.** Real folders in `Documents\Quill`, with daily backups. No account, no telemetry.
- **Sync your way.** Put the notes folder in Google Drive, OneDrive or Dropbox. Edits made on two PCs at once are both kept.

Pen actions, keyboard shortcuts, sync and backups are in the [guide](docs/guide.md).

## Build from source

Requires Windows, the .NET 10 SDK, and Visual Studio 2022/2026 with the **WinUI application development** workload (or just the SDK for the command line).

```powershell
git clone https://github.com/basic-cc/quill
cd quill
dotnet run --project src/Quill.App -p:Platform=x64      # or -p:Platform=ARM64
dotnet test tests/Quill.Core.Tests                      # core tests, any OS
```

Code layout, installer builds and releases: [docs/development.md](docs/development.md).

## License

Copyright © 2026 basic-cc. Free software under the [GNU General Public License v3.0](LICENSE), without any warranty: use, study,
share and change it, and release any version you distribute under the same license, with its source code.

**Additional permission (GPL-3.0 section 7).** As a special exception, the copyright holder gives you permission to
combine Quill with the Microsoft Windows App SDK, the .NET runtime and other Microsoft-provided Windows runtime
libraries, and to distribute the combination, even where those libraries are bundled with Quill rather than being
part of Windows. The GPL-3.0 still applies to Quill's own code. If you modify Quill, you may extend this exception
to your version, but you are not obliged to.

Bundled third-party components and their licenses: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
