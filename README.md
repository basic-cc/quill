<p><img src="docs/assets/icon.png" width="96" alt="Quill app icon"></p>

# Quill

**Actually good stylus and text hybrid notetaking.**

Type and handwrite conveniently. All local, finally on Windows.

## Download

| | |
| --- | --- |
| **[Quill-Setup-x64.exe](https://github.com/basic-cc/quill/releases/latest/download/Quill-Setup-x64.exe)** | Intel / AMD. Most Surface Pro models. **Use this if unsure.** |
| [Quill-Setup-ARM64.exe](https://github.com/basic-cc/quill/releases/latest/download/Quill-Setup-ARM64.exe) | Snapdragon. Surface Pro 11 and later, Surface Laptop 7. |

Or with [winget](https://learn.microsoft.com/windows/package-manager/winget/), which picks the right one for your PC:

```powershell
winget install basic-cc.Quill
```

Windows 10 1809 or later.

Not sure which? **Settings → System → About → System type.** "x64-based processor" means x64. "ARM-based processor" means ARM64.

Windows SmartScreen warns about unsigned apps the first time: **More info → Run anyway.**
No installer wanted: [Quill-x64.zip](https://github.com/basic-cc/quill/releases/latest/download/Quill-x64.zip) / [Quill-ARM64.zip](https://github.com/basic-cc/quill/releases/latest/download/Quill-ARM64.zip). Unzip anywhere, run `Quill.exe`.
All releases and checksums: [Releases](https://github.com/basic-cc/quill/releases).

---

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/assets/screenshot-dark.png">
  <img src="docs/assets/screenshot-light.png" alt="Quill: a Physics notebook open on the Heat engines page, with typed lines and a handwritten efficiency formula">
</picture>

## What it is

- **Text and ink on the same page.** You type by default. When the pen touches the page, it writes. Below a block, between blocks, or over text.
- **Ink that grows.** Drawing areas open where the pen lands and extend as you write.
- **Full pen support.** Pressure, eraser end, hold the barrel button for straight lines. Fingers scroll, they don't scribble.
- **Handwriting is searchable.** Ink is recognised in the background. Lasso it to convert to text.
- **Structure.** Notebooks, folders, pages. Blocks for text, headings, lists, checklists, quotes, code, LaTeX math, images and drawings.
- **Formatting bar.** A slim bar above the page for paragraph styles (Normal text, Title, Subtitle, Headings), font size, bold, italic, underline, text colour, highlight, links, images, alignment, line spacing, lists, indent and clear formatting.
- **Slash commands.** Type `/` for a menu of block types, equations, a date picker and more.
- **Full Markdown support** Plus vector PDF export, and PDF import to annotate (pick the pages you want from thumbnails first).
- **Zoom.** Pinch, Ctrl+wheel or Ctrl +/− zoom text, ink and PDF pages together.
- **Your notes are files.** Notebooks and folders are real folders in `Documents\Quill`, each page a `.quillnote` file. Browse, copy or sync them in File Explorer, with a picture of the page as the file's thumbnail and in the preview pane.
- **Local.** No sync service, no telemetry. Daily zip backups, point them at any folder.
- **No-account sync via Google Drive, OneDrive and Dropbox.** Move your notes folder into one from Settings to sync between PCs. Edits made on two PCs at once are both kept.

## Pen

| Action | Result |
| --- | --- |
| Pen down below or between blocks | New drawing area, already writing |
| Pen down on text | Drawing area below that block. **… → Write over text** annotates on top instead: the writing stays with that text when you edit or drag it |
| Eraser end | Erases strokes |
| Barrel button held while writing | Straight line. Settings → **Holding the pen button while writing** → Lasso select makes it a lasso instead: convert to text, copy, cut, delete, recolour, move |
| Finger or mouse | Scroll and select. **… → Draw with mouse and touch** to change |

Toolbar: undo, redo, pen (ballpoint, fountain, pencil), highlighter, eraser, line, shapes, lasso, colours, move, paste.

## Keyboard

| Keys | Result |
| --- | --- |
| `#` `##` `###` + space | Heading 1 / 2 / 3 |
| `-` + space | Bullet list |
| `1.` + space | Numbered list |
| `[]` + space | Checklist |
| `>` + space | Quote |
| ```` ``` ```` | Code block |
| `$$` | Math equation (LaTeX) |
| `---` | Divider |
| `Enter` | New block |
| `Tab` / `Shift+Tab` | Indent / outdent list item |
| `Ctrl+Enter` | Toggle checklist item |
| `Ctrl+A` | Select the text of every block on the page (drag across blocks to select part of it) |
| `Ctrl+Alt+1` `2` `3` | Heading 1 / 2 / 3 |
| `Ctrl+Alt+0` | Body text |
| `Ctrl+B` / `Ctrl+I` / `Ctrl+U` | Bold / italic / underline |
| `Ctrl+K` | Insert or edit a link (`Ctrl`+click opens it) |
| `Ctrl+Shift+.` / `Ctrl+Shift+,` | Bigger / smaller text |
| `Ctrl+Shift+L` `E` `R` `J` | Align left / center / right / justify |
| `Ctrl+Shift+7` `8` `9` | Numbered list / bullet list / checklist |
| `Ctrl+[` / `Ctrl+]` | Outdent / indent list item |
| `Ctrl+\` | Clear formatting |
| `/` | Command menu: headings, lists, checklist, quote, code, math, divider, drawing area, date, today, time |
| `Ctrl+=` / `Ctrl+-` / `Ctrl+0` | Zoom in / out / reset |

Markdown shortcuts work at the start of a block. `/` works at the start of a block or after a space; keep typing to filter (`/h2`, `/latex`, `/todo`), Enter to pick, Esc to dismiss.

### Tool shortcuts

These single keys work whenever you aren't typing in a text box, so they never get in the way of your writing. Press `?` (or `F1`) on a page to see them in the app.

| Key | Tool |
| --- | --- |
| `Q` | Pen |
| `H` | Highlighter |
| `E` | Eraser |
| `L` | Straight line |
| `T` | Shapes (press again to switch shape) |
| `S` | Select (press again for lasso or rectangle) |
| `1` `2` `3` | Fine / medium / bold size for the current tool |
| `W` | Write on top of text on / off |
| `?` / `F1` | Show the shortcuts |

Formatting exports to Markdown as `**bold**`, `*italic*`, `~~strikethrough~~` and `[links](…)`, and Markdown imports keep them. Colours, highlights, sizes and underline stay in Quill (PDF export is plain text for now).

Math blocks render LaTeX as you type. Enter finishes the equation, Shift+Enter adds a line, click it to edit. Equations export to Markdown as `$$…$$` and to PDF as typeset images.

## Your data

Notes live in `Documents\Quill\` as folders and `.quillnote` files (`Notebook\Folder\Page.quillnote`), so they show up in File Explorer.
Rename, move or delete them there and Quill follows. Right-click anything in the sidebar → **Open file location**.
Settings and the search index are in `%LOCALAPPDATA%\Quill\`. Updating or uninstalling never touches either.
Older builds kept everything in `quill.db`; the first launch converts it and keeps the old file.
Backups go to `Documents\Quill Backups` daily, 14 kept. Change folder, frequency and count in **⚙ Settings → Backups**.
Restoring backs up the current state first.

Handwriting recognition uses the Windows recogniser. If Convert to text fails, add a handwriting language under
**Settings → Time & language → Language & region → your language → Language options → Handwriting**.

More detail: [docs/guide.md](docs/guide.md).

## Build from source

Requires Windows, the .NET 10 SDK, and Visual Studio 2022/2026 with the **WinUI application development** workload (or just the SDK for the command line).

```powershell
git clone https://github.com/basic-cc/quill
cd quill
dotnet run --project src/Quill.App -p:Platform=x64      # or -p:Platform=ARM64
```

In Visual Studio: open `Quill.sln`, pick **x64** or **ARM64**, set **Quill.App** as startup project, press F5.

```powershell
dotnet test tests/Quill.Core.Tests   # core tests, any OS
```

Release build, same as CI:

```powershell
dotnet publish src/Quill.App -c Release -p:Platform=x64 -p:SelfContained=true -o out/x64
iscc /DArch=x64 installer\quill.iss     # Inno Setup 6, writes dist\Quill-Setup-x64.exe
```

Stack: WinUI 3 (Windows App SDK 1.8), .NET 10, Win2D, SQLite. Layout and release process: [docs/development.md](docs/development.md).

## License

Copyright © 2026 basic-cc.

Quill is free software: you can redistribute it and/or modify it under the terms of the
[GNU General Public License v3.0](LICENSE) as published by the Free Software Foundation. You can use, study, share
and change it, and any version you distribute, modified or not, must also be released under the GPL-3.0 with its
source code.

Quill is distributed in the hope that it will be useful, but WITHOUT ANY WARRANTY; without even the implied warranty
of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the [LICENSE](LICENSE) for details.

**Additional permission (GPL-3.0 section 7).** As a special exception, the copyright holder gives you permission to
combine Quill with the Microsoft Windows App SDK, the .NET runtime and other Microsoft-provided Windows runtime
libraries, and to distribute the combination, even where those libraries are bundled with Quill rather than being
part of Windows. The GPL-3.0 still applies to Quill's own code. If you modify Quill, you may extend this exception
to your version, but you are not obliged to.

Bundled third-party components and their licenses: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
