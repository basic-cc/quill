# Guide

## Structure

Notebooks → Folders (sections) → Pages → Blocks. Blocks are text, headings, lists, checklists, quotes, code, dividers, images and drawing areas.

## Search

Top left. Covers page titles, text, and handwriting. Ink is recognised in the background so it is searchable without converting it.

## Home

Quill opens on Home, a page of widgets:

- **Statistics.** How much ink you've written with the pen (pen, pencil and fountain pen strokes; highlighter is counted separately), plus pen strokes, notes, notebooks, words typed, handwritten notes and to-dos done. It counts what's in your notes now, so erased ink doesn't count. The ↻ button recounts.
- **Recent notes.** The pages you edited last. Click one to open it.
- **Changelog and feedback.** One widget with two sections that start collapsed; tap a section's header to open it.
  - **Changelog.** What's new in each update (from `CHANGELOG.md`).
  - **Submit feedback.** Pick Bug, Idea or Other, write a summary and details, and press **Send**. It goes straight to the developer by email. Tick **I'd like a reply** and add your email address if you want an answer. If sending fails, the text is copied to the clipboard so it isn't lost.

Drag a widget by its header to move it; the others make room, and Quill remembers the order. The **⋯** menu on each widget (or Ctrl+Shift+arrow keys) moves it without dragging, and **Reset layout** puts everything back. Two or three columns on a wide window, one on a narrow one.

## Sidebar

- **Title bar.** The left button shows or hides the sidebar.
- **Expand** (the arrow right of search) pops the notebook explorer out into a large tile view with breadcrumbs. Press it again, or open a page, to go back.
- **Home** opens the Home page (see above). **⚙ Settings → When Quill opens** picks Home or the last page you had open.
- **Open file location** and **⋯** (more options) appear when you hover or select a notebook, folder or page. **⋯** is the same menu as right-clicking it.
- **New.** Double-click for a new page. Click once for page, notebook or folder. The arrow beside it imports a PDF or Markdown file.
- **⚙ Settings.** Theme, start page, pen options, notes folder, backups.

## Import, export and backups

Right-click any notebook, folder or page, or use its **⋯** button.

- **Export** a page, folder or notebook to PDF (vector text and ink) or Markdown. Markdown export asks how to carry drawings: as PNGs in an `images` folder beside the `.md` (the default, works everywhere; tick **Save as a .zip** to keep them together), or **Single file** with the pictures embedded in the `.md` (GitHub and some sites block those). Ink exports in its paper colours, like PDF, so dark-mode ink comes out dark on white.
- **Import** Markdown files, or a PDF to annotate (the arrow next to **New**, or right-click a folder). Each PDF page becomes a drawing area with the page behind your ink.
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

Set the `QUILL_DATA` environment variable to keep notes, settings and index together in another folder.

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
