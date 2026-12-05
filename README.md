# Quill

A Windows notebook built for the pen. You type by default, and the moment the pen touches the page it writes ink.
It sits somewhere between Apple Notes on the iPad, Google Docs and OneNote, with more structure than OneNote:

**Notebooks → Sections → Pages → Blocks** (text, headings, lists, checklists, quotes, code, LaTeX math, dividers, images and drawing areas).

Built with WinUI 3 (Windows App SDK 1.8), .NET 10, Win2D for ink rendering and SQLite for storage. Local only.

## Run it

You need Windows 10 (1809) or later.

### Option A: Visual Studio 2022/2026

1. Install Visual Studio with the **.NET desktop development** workload and the **WinUI application development** (Windows App SDK) component.
   Make sure the **.NET 10 SDK** is installed (`dotnet --list-sdks`).
2. Open `Quill.sln`.
3. Pick the platform in the toolbar: **x64** for Intel/AMD Surfaces, **ARM64** for Snapdragon Surfaces (Surface Pro 11 and later).
4. Make sure **Quill.App** is the startup project (right-click it, then *Set as Startup Project*) and press **F5**.

### Option B: command line

```powershell
dotnet run --project src/Quill.App -p:Platform=x64      # or -p:Platform=ARM64
```

### Option C: install the latest build and keep it updated (recommended)

Every push to `main` is built by GitHub Actions. The updater downloads the newest successful build for your
machine (ARM64 or x64), installs it to `%LOCALAPPDATA%\Programs\Quill`, adds a Start menu shortcut and launches it.
Your notes (in `%LOCALAPPDATA%\Quill`) are never touched.

One-time setup in PowerShell (the repo is private, so the GitHub CLI handles sign-in):

```powershell
winget install --id GitHub.cli
gh auth login            # choose GitHub.com, HTTPS, sign in with a browser
```

First install, from any PowerShell window:

```powershell
gh api repos/basic-cc/quill/contents/scripts/update-quill.ps1 -H "Accept: application/vnd.github.raw" > "$env:TEMP\update-quill.ps1"
powershell -ExecutionPolicy Bypass -File "$env:TEMP\update-quill.ps1" -RegisterAtSignIn
```

(Or download `Quill-ARM64`/`Quill-x64` from the latest run under **Actions → Build**, unzip, and double-click **Update Quill.cmd**.)

After that you never need to do anything:

- `-RegisterAtSignIn` (above) checks for a new build every time you sign in to Windows. Remove it with `-UnregisterAtSignIn`.
- Quill itself checks every few hours and shows **Update available → Update and restart**.
- You can always double-click **Update Quill.cmd** in `%LOCALAPPDATA%\Programs\Quill` to update on demand
  (`-Force` reinstalls, `-NoLaunch` doesn't start Quill afterwards).

## Using it

| You do | Quill does |
| --- | --- |
| Type | Text goes into the current block. Enter makes a new block. |
| Put the pen down below or between blocks | A drawing area opens right there and you're writing. It grows as you write. |
| Put the pen down on text | A drawing area opens just below that block. (Turn on **… → Write over text** to annotate on top of the text instead.) |
| Flip the pen (eraser end) | Erases whole strokes. |
| Hold the pen's barrel button and circle ink | Lasso select. Then **Convert to text**, copy, cut, delete, recolour, or drag to move. |
| Finger or mouse | Scrolls and selects (no accidental ink). **… → Draw with mouse and touch** if you want them to draw. |

**Toolbar:** undo, redo · pen (tap again for ballpoint / fountain / pencil and thickness) · highlighter · eraser · straight line ·
shapes (rectangle, ellipse, triangle, arrow) · lasso · black / blue / red + custom colour · move (pen scrolls) · paste · more.

**Markdown shortcuts** at the start of a block: `# `, `## `, `### ` headings · `- ` bullets · `1. ` numbers · `[] ` checklist ·
`> ` quote · ```` ``` ```` code · `---` divider · `$$` math. Tab / Shift+Tab indent list items. Ctrl+Enter ticks a checklist item.
Ctrl+Alt+1/2/3/0 set heading 1/2/3/text.

**Slash commands:** type `/` anywhere (start of a block or after a space) for a menu of headings, lists, checklist, quote,
code, **math equation**, divider, drawing area, **date** (calendar picker), today / tomorrow / yesterday and the current time.
Keep typing to filter (`/h2`, `/latex`, `/todo`), arrow keys and Enter to pick, Esc to dismiss.

**Math:** a math block takes LaTeX (`\frac{a}{b}`, `\sqrt{x}`, `\int_0^1`, `\sum`, Greek letters, matrices…) and renders it
as you type. Enter finishes the equation (Shift+Enter for a new line); click the equation to edit it again. Equations export
to Markdown as `$$…$$` and to PDF as typeset images.

**Zoom:** pinch, Ctrl+mouse wheel, or Ctrl + / Ctrl − zoom the page, text, ink and PDF pages alike (50%–400%). Ctrl+0 or the
zoom badge in the corner resets to 100%.

**Search** (top left) covers page titles, text, and handwriting (Quill recognises your ink in the background so you can search it).

**Library menu** (… at the bottom left; also right-click any notebook/section/page):

- Export a page, section or whole notebook to **PDF** (vector text and ink) or **Markdown** (ink saved as SVG next to the `.md`).
- Import **Markdown** files, or a **PDF** to annotate (each PDF page becomes a drawing area with the page behind your ink).
  Before a PDF is imported you see every page as a thumbnail with a checkbox, so you can pick just the pages you need (or type ranges like `1-3, 7`).
- **Backups:** daily zip snapshots to `Documents\Quill Backups` by default (keeps 14). Change the folder, frequency or count in
  *Backup settings*; pointing it at a OneDrive/Dropbox folder gives you an off-device copy. *Restore from backup* backs up your
  current notes first, so a restore can be undone.

Handwriting recognition uses Windows' built-in recogniser. If Convert to text says it couldn't read your writing, add a
handwriting language under **Settings → Time & language → Language & region → (your language) → Language options → Handwriting**.

## Where your data lives

`%LOCALAPPDATA%\Quill\` holds `quill.db` (SQLite) and `attachments\` (images, imported PDF pages).
Set the `QUILL_DATA` environment variable to use another folder (handy for testing).

## Project layout

```
src/Quill.Core     Models, SQLite store + full-text search, ink geometry, PDF/Markdown export, Markdown import, backups.
                   Plain .NET 10, no Windows dependencies, fully unit tested.
src/Quill.App      WinUI 3 app. The UI is written in C# (no .xaml pages).
  Editor/          PageEditor (block stream + pen routing), TextBlockView, InkBlockView, image/divider blocks
  Ink/             Toolbar, tool state, Win2D renderer, undo stack, handwriting recognition
  Services/        Dialogs/pickers, PDF import
tests/             xUnit tests for Quill.Core
```

`dotnet test tests/Quill.Core.Tests` runs the core tests on any OS. The app also compiles on Linux/macOS
(`dotnet build src/Quill.App`) as a type check, but only runs on Windows.

## Roadmap

- [x] Phase 1: notebook tree, text blocks, ink blocks + toolbar, search, autosave
- [x] Phase 2: PDF and Markdown export
- [x] Phase 3: scheduled zip backups with restore
- [x] Phase 4: Markdown and PDF import
- [ ] Phase 5: inline bold/italic/links, drag to reorder blocks and pages, tags, templates, dark-mode paper, partial (pixel) eraser,
      tables, page thumbnails
