# Guide

## Structure

Notebooks → Sections → Pages → Blocks. Blocks are text, headings, lists, checklists, quotes, code, dividers, images and drawing areas.

## Search

Top left. Covers page titles, text, and handwriting. Ink is recognised in the background so it is searchable without converting it.

## Library menu

**…** at the bottom left, or right-click any notebook, section or page.

- **Export** a page, section or notebook to PDF (vector text and ink) or Markdown (ink saved as SVG beside the `.md`).
- **Import** Markdown files, or a PDF to annotate. Each PDF page becomes a drawing area with the page behind your ink.
- **Backups.** Daily zip snapshots to `Documents\Quill Backups`, 14 kept. Change folder, frequency and count in *Backup settings*.
  Point it at a OneDrive or Dropbox folder for an off-device copy. *Restore from backup* backs up the current state first, so a restore can be undone.

## Data location

`%LOCALAPPDATA%\Quill\` holds `quill.db` (SQLite) and `attachments\` (images, imported PDF pages).
Set the `QUILL_DATA` environment variable to use another folder.

## Handwriting recognition

Uses the built-in Windows recogniser. If *Convert to text* can't read your writing, add a handwriting language:
**Settings → Time & language → Language & region → your language → Language options → Handwriting**.

## Updating

Download the newest exe from [Releases](https://github.com/basic-cc/quill/releases/latest) and replace the old one. Notes are stored separately and are not affected.
