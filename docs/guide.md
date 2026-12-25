# Guide

## Tour

The first time Quill opens, a tour of about a minute points out the main controls. Arrow keys or **Next** move through it, **Skip** or Esc ends it, and **⚙ Settings → Tour** shows it again.

## Structure

Notebooks → Folders (sections) → Pages → Blocks. Blocks are text, headings, lists, checklists, quotes, code, dividers, images and drawing areas.

## Search

At the top of the sidebar. Covers page titles, text, and handwriting. Ink is recognised in the background so it is searchable without converting it.

## Home

Quill opens on Home, a page of widgets:

- **Statistics.** How much ink you've written with the pen (pen, pencil and fountain pen strokes; highlighter is counted separately), plus pen strokes, notes, notebooks, words typed, handwritten notes and to-dos done. It counts what's in your notes now, so erased ink doesn't count. The ↻ button recounts.
- **Recent notes.** The pages you edited last. Click one to open it.
- **Changelog and feedback.** One widget with two sections that start collapsed; tap a section's header to open it.
  - **Changelog.** What's new in each update (from `CHANGELOG.md`).
  - **Submit feedback.** Pick Bug, Idea or Other, write a summary and details, and press **Send**. It goes straight to the developer by email. Tick **I'd like a reply** and add your email address if you want an answer. If sending fails, the text is copied to the clipboard so it isn't lost.

Drag a widget by its header to move it; the others make room, and Quill remembers the order. The **⋯** menu on each widget (or Ctrl+Shift+arrow keys) moves it without dragging, and **Reset layout** puts everything back. Two or three columns on a wide window, one on a narrow one.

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
| `Ctrl+A` | Select the text of every block on the page (drag across blocks to select part of it). |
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

## Sidebar

The sidebar is a panel floating over the left edge of the window. In a narrow window it covers the page, and closes when you pick one.

- **Title bar.** The button at the top left shows or hides the sidebar. Next to Quill is the open page's name.
- **Page number.** The pill at the bottom right shows where you are in the page ("Page 2 out of 5"): PDF pages for an imported PDF, US Letter pages for other notes. The zoom level joins it while you scroll or zoom.
- **Flip through pages.** With the sidebar hidden, rest the mouse near the left edge and a wheel of pages turns into view with the open one in the middle. Scroll with the mouse wheel or touchpad, drag the wheel up or down, or click a page on it to go straight there. With a finger, drag up or down the very edge. Each notch moves one page within the folder. On Home it carries on from the last page you had open. The next page fills with colour as you get closer to it. Keep going at the folder's end to reach the next folder in the notebook, which takes three. Folder names show in the gaps between their pages, and the notebook's name at its start and end. Prefer something simpler? **⚙ Settings → Flip through pages at the left edge → Sidebar panel** slides the sidebar out instead; scrolling goes through the pages in the same way, and a pen bar docked on the left moves aside for it.
- **Expand.** The sidebar stretches out, lightens a little and shows an arrow on its right edge when you point at it. Click any empty part of it, or that arrow, to open your notebooks across the whole window as large tiles, with breadcrumbs, search and New. Press Esc or the arrow at the top left, or open a page, to go back.
- **Thumbnails.** Every page shows a picture of itself in the expanded view. It updates a few seconds after you stop writing. Pages that are only in the cloud show an icon until they download.
- **Home**, the button left of search, opens the Home page (see above). **⚙ Settings → When Quill opens** picks Home or the last page you had open.
- **Open file location** and **⋯** (more options) appear when you hover or select a notebook, folder or page. **⋯** is the same menu as right-clicking it.
- **New page.** Click for a new page. The arrow beside it makes a notebook or folder, or imports a PDF or Markdown file.
- **Title and date.** They sit at the top of the page. **⚙ Settings → Title and date in the top left corner** takes them off the page and shows them left of the formatting bar instead. A page's **⋯** menu in the sidebar changes it for that page only.
- **⚙ Settings.** Theme, start page, pen options, notes folder (move it into Google Drive, OneDrive or Dropbox), backups.

## Import, export and backups

Right-click any notebook, folder or page, or use its **⋯** button.

- **Export** a page, folder or notebook to PDF (vector text and ink) or Markdown. To see where the PDF's pages will start and end, turn on **… → Show page dividers** in the pen toolbar. Markdown export asks how to carry drawings: as PNGs in an `images` folder beside the `.md` (the default, works everywhere; tick **Save as a .zip** to keep them together), or **Embed drawings in the .md** for a single file (GitHub and some sites block those pictures). Drawings over text become separate pictures below that text; PDF keeps them in place. Ink exports in its paper colours, like PDF, so dark-mode ink comes out dark on white.
- **Import** Markdown files, or a PDF to annotate (the arrow next to **New page**, or right-click a folder). Each PDF page becomes a drawing area with the page behind your ink. The **…** menu on such a page exports it as a PDF with your ink, or lets you pick from the pages imported with it. The resize button makes one page or the whole PDF smaller, and **Add page below** adds a blank one.
- **Backups.** Daily zip snapshots to `Documents\Quill Backups`, 14 kept. Change folder, frequency and count in **⚙ Settings → Backups**.
  Point it at a OneDrive or Dropbox folder for an off-device copy. *Restore from backup* backs up the current state first, so a restore can be undone.

## Data location

```
Documents\Quill\
  My Notebook\                 a notebook
    Quick Notes\               a folder (section)
      Welcome to Quill.quillnote   a page
  .quill\attachments\          images and imported PDF pages (hidden)
```

- A `.quillnote` page is UTF-8 JSON: title, blocks and ink strokes. Notebooks and folders carry a hidden `.quill.json` (id, colour, order).
- Pages saved by earlier test builds as `.quill` files are renamed to `.quillnote` the next time Quill starts.
- Changes made in File Explorer (rename, move, copy, delete) are picked up immediately. Deleting inside Quill uses the Recycle Bin.
- `%LOCALAPPDATA%\Quill\` holds settings and the search index (`index.db`). It is rebuilt from the files if deleted.
- Upgrading from a build with `quill.db`: the first launch converts it to folders and files and keeps it as `quill-v1-before-folders.db`. Old backups still restore.

Set the `QUILL_DATA` environment variable to keep notes, settings, index and backups together in another folder. Backups go to its hidden `.quill\backups` folder until you pick another in **Settings → Backups**.

## Syncing with Google Drive, OneDrive or Dropbox

Quill has no sync service of its own, but its notes are plain files, so any sync app can carry them between PCs.

- **⚙ Settings → Notes folder → Change…** and pick a folder in Google Drive, OneDrive or Dropbox. If the folder is empty, Quill copies your notes there and restarts. If it already has Quill notes (synced from another PC), Quill switches to them. Pick a busy folder like *My Drive* and the notes go in a `Quill` folder inside it. Your old folder is never deleted.
- Settings and the search index stay on each PC in `%LOCALAPPDATA%\Quill`, so the sync app never touches a database.
- Pages synced in from another PC show up within about 30 seconds, or as soon as you switch back to Quill. An open page with no unsaved edits reloads to show them.
- If a page was edited on two PCs at once, nothing is lost. Your version keeps the page's name and the other one is kept beside it as *Page (other version)*. Copies a sync app makes on its own, like *Page (1)*, show up as separate pages.
- Online-only files (Files On-Demand, streamed Google Drive files) download when you open them. Offline, Quill tells you the page couldn't be downloaded instead of opening a blank one.
- Images and imported PDF pages live in the hidden `.quill` folder inside the notes folder. Make sure your sync app includes it.

## Crash logs

If Quill runs into an error, it saves a crash report in `%LOCALAPPDATA%\Quill\logs\` (the newest 20 are kept), next to
`quill.log`, a small running log that rotates to `quill.old.log`. **Settings → Crash logs → View** lists them; select one
and press **Copy report** to paste it into a bug report, or **Open folder** to find the file. If Quill closed because of an
error, it tells you the next time it starts.

Reports hold the error, its stack trace, the Quill and Windows versions and the last lines of the log. They never hold
the text of your notes, your Windows user name is shortened to `%USERPROFILE%`, and nothing is sent anywhere.

## Handwriting recognition

Uses the built-in Windows recogniser. If *Convert to text* can't read your writing, add a handwriting language:
**Settings → Time & language → Language & region → your language → Language options → Handwriting**.

## Updating

Run the newest installer from [Releases](https://github.com/basic-cc/quill/releases/latest). It upgrades in place. Notes are stored separately and are not affected.
