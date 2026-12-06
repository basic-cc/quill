# Guide

## Structure

Notebooks → Folders (sections) → Pages → Blocks. Blocks are text, headings, lists, checklists, quotes, code, dividers, images and drawing areas.

## Search

Top left. Covers page titles, text, and handwriting. Ink is recognised in the background so it is searchable without converting it.

## Sidebar

- **Title bar.** The left button shows or hides the sidebar.
- **Expand** (the arrow right of search) pops the notebook explorer out into a large tile view with breadcrumbs. Press it again, or open a page, to go back.
- **Home** opens your landing page. It starts as "Welcome to Quill". Edit or rename it like any page, or right-click another page → *Set as landing page*. **⚙ Settings → When Quill opens** picks the landing page or the last page you had open.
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
      Welcome to Quill.quill   a page
  .quill\attachments\          images and imported PDF pages (hidden)
```

- A `.quill` page is UTF-8 JSON: title, blocks and ink strokes. Notebooks and folders carry a hidden `.quill.json` (id, colour, order).
- Changes made in File Explorer (rename, move, copy, delete) are picked up immediately. Deleting inside Quill uses the Recycle Bin.
- `%LOCALAPPDATA%\Quill\` holds settings, the search index (`index.db`) and the log. It is rebuilt from the files if deleted.
- Upgrading from a build with `quill.db`: the first launch converts it to folders and files and keeps it as `quill-v1-before-folders.db`. Old backups still restore.

Set the `QUILL_DATA` environment variable to keep notes, settings and index together in another folder.

## Handwriting recognition

Uses the built-in Windows recogniser. If *Convert to text* can't read your writing, add a handwriting language:
**Settings → Time & language → Language & region → your language → Language options → Handwriting**.

## Updating

Run the newest installer from [Releases](https://github.com/basic-cc/quill/releases/latest). It upgrades in place. Notes are stored separately and are not affected.
