# Changelog

What's new in Quill, newest first. This file is built into the app and shown in the Changelog widget on the Home page,
so write entries for people using Quill: one `## date · title` heading per change, then short bullets.

## 2026-12-29 · Page view keeps writing on its sheet
- In page view, writing at the bottom of a sheet no longer sometimes jumps to the top of the next one. In the PDF, it stays on the same page too.

## 2026-12-29 · Saving no longer interrupts writing
- Quill saves your page in the background, so typing and drawing carry on without a pause. Before, it stood still for a moment each time another app, such as a sync app, had the page's file locked.

## 2026-12-26 · v1.2.2
- **Scrolling:** the mouse wheel, touchpad and a finger scroll the page again when they're over a drawing area or blank space.

## 2026-12-25 · v1.2.1
- **Title in the corner:** the title and date no longer run into the formatting bar. When there isn't room beside it, they get a line of their own above it.

## 2026-12-25 · v1.2.0
- **Floating sidebar:** point at the sidebar and click its arrow to open your notebooks across the whole window, with a picture of every page. Press Esc to go back.
- **Page wheel:** with the sidebar hidden, point near the left edge and scroll to flip through your pages. It turns smoothly, and only the page you stop on opens. Settings can show the sidebar there instead.
- **Page view:** put a note on separate, numbered sheets of paper, and get the same pages in its PDF. Choose it for one note from its **⋯** menu in the sidebar, or for every note in **Settings → General → Page layout**. One continuous page is still the default, and **Show page dividers** in the toolbar's ⋯ menu shows where its PDF pages start.
- **PDFs:** export only the pages you pick, with your writing on them and in their original size. Resize one page or all of them, and use **Add page below** for a blank one. Text in PDFs you import from now on stays selectable and searchable when you export; import an older PDF again to get this.
- **Select across blocks:** drag from one block into others, or press Ctrl+A for the whole page, then copy, cut, delete or type over it. One Ctrl+Z brings it all back.
- **Title and date:** turn off **Show title and date on page** in **Settings → General** to show them in the top left corner instead. A page's **⋯** menu in the sidebar changes it for that page only.
- **Tour:** a short tour runs the first time you open Quill. See it again from **⚙ Settings → Tour**.
- **New page** makes a page with one click. The arrow beside it makes notebooks and folders, and imports PDF and Markdown files.
- **Page name, number and zoom:** the open page's name is in the title bar, and its number and the zoom level are at the bottom right.
- **Text size:** normal text, lists and quotes start at size 11 instead of 15, in the notes you already have too. Sizes you picked yourself stay, except 15.
- **Toolbar:** it stays open while you write, its ⋯ menu is shorter, and the write-over-text button is orange while it's on. To convert or delete ink, select it first. Press `?` or F1 for keyboard shortcuts.
- **Settings** is shorter. To put the Home widgets back in place, choose **Reset layout** in any widget's ⋯ menu.
- **Markdown exports** keep what you wrote over text, as separate pictures below it.
- **Smaller and faster:** Quill takes up about a quarter less disk space and opens sooner, and long pages scroll more smoothly. It also keeps up with very fast typing and no longer slows down the longer it stays open.
- **Backups:** they were empty if your backup folder has your notes folder inside it. If you chose one like that, press **Back up now** once. A damaged backup is now refused before any of your notes change.
- **Safer notes:** if another app has a page locked, your changes are kept as a separate page called "(unsaved changes)". A damaged page no longer stops Quill from opening, and pages that went missing while being renamed come back.
- **Fixes:** crashes when writing with the pen, typing fast and closing Quill, a freeze when deleting a blank line below a drawing, undo changing the wrong lines, and coloured text turning plain when you switch between light and dark.

## 2026-12-14 · v1.1.0
- Version 1.1.0 has everything from here down. Anything above came later.

## 2026-12-14 · Markdown shortcuts keep up with fast typing
- Typing `# `, `- `, `[] `, `> ` or three backticks and carrying straight on now always turns the line into a heading, list, checklist, quote or code block. Before, a fast typist could sometimes get past the space before Quill noticed, and the line stayed plain text.
- The cursor stays after what you typed when a line turns into a list, instead of jumping to the start.
- Writing with the pen right up to the edge of the page no longer logs an error.

## 2026-12-12 · List text keeps its size after zooming
- Text that says 15 in the size box now also looks 15 after you zoom. Quill puts each line back at its saved size if the editor redraws it bigger or smaller.

## 2026-12-10 · Fast typing fixes
- Pressing Enter right after the last letter of a line no longer loses the line. The same goes for Backspace and Delete at the edge of a block.
- Ctrl+= and Ctrl+− zoom in and out while you're typing, not only after you click away from the text.

## 2026-12-08 · Writing over text stays with its text
- Handwriting on top of text now moves with the text under it: type above it, drag the block, or press Enter in the middle, and the writing stays over the same words.
- Each piece of writing over text has its own blue grip at the left of the page, always showing: drag it to move the writing together with its text. Writing across two blocks joins them into one area.
- A faint outline shows a writing area while the pen or mouse is over it. Drag its top or bottom edge to take in more blocks or fewer; it snaps to the blocks' edges, and Ctrl+Z puts it back. Erase all the writing in an area and the area goes away.
- Writing over text can use the whole width of the window.
- Deleting a block takes its writing with it, and Ctrl+Z brings both back.
- Notes keep their writing over text exactly as before, in every older note and in PDF exports.

## 2026-12-08 · Sync with Google Drive, OneDrive and Dropbox
- Move your notes folder anywhere from Settings → Notes folder → Change…, such as Google Drive, OneDrive or Dropbox, to sync your notes between PCs. Pick a folder that already has Quill notes and Quill opens those.
- If a page was edited on two PCs at once, both versions are kept: the other one appears beside it as "(other version)".
- Pages your sync app brings in from another PC show up within 30 seconds, and an open page reloads to show them.
- Pages stored online only now say they couldn't be downloaded when you're offline, instead of doing nothing.
- Saving retries for a moment when a sync app has the file locked.

## 2026-12-08 · Crash logs you can see
- If Quill runs into an error it saves a crash report on your PC. Open Settings → Crash logs to read them, copy one for a bug report or open the folder.
- If Quill closed because of an error, it tells you the next time it starts.
- Reports hold error details only, never the text of your notes, and nothing is sent anywhere.

## 2026-12-08 · Font size stays put when you zoom
- The font size box now shows the same number at every zoom level, in lists and everywhere else, and text you type no longer picks up an odd size like 14.5 from the editor's rounding.

## 2026-12-08 · Easier code blocks
- Code in code blocks is a little smaller, so more of each line fits.
- Tab indents code instead of jumping to the language picker. Shift+Tab outdents, and both work on several selected lines at once.

## 2026-12-08 · Writing over text in exports
- PDF exports now include what you wrote over your text, on top of the same paragraphs, and so do the page pictures in File Explorer.
- Older pages get the same treatment: open a page once and its PDF lines up exactly.
- Markdown can't draw over text, so a Markdown export adds a short note on pages that have writing over text, pointing you to PDF.

## 2026-12-06 · v1.0.0 — the first release
- A stylus-first notebook for Windows. Type by default; touch the pen to the page and it writes, below a block, between blocks or right on top of your text.
- Drawing areas open where the pen lands and grow as you write. Ink near an area joins it, and areas you write across become one. Tap the + at an area's bottom edge for more room.
- Select ink with the lasso or a mouse rectangle, then move, resize, rotate, recolour, copy or convert it to text. Handles and shapes drag with a finger too.
- Lines snap to horizontal, vertical and 45° when you're close. Shapes have fills and a border weight slider.
- An icon-only pen bar with three sizes each for the pen, highlighter and eraser, and a toggle to write only in drawing areas or over your text.
- Single-key tool shortcuts when you aren't typing: Q pen, H highlighter, E eraser, L line, T shapes, S select, 1/2/3 for size. Press ? to see them all.
- Every block has a grip: drag it to move the block (drawing areas too), or click it for the block menu.
- A formatting bar with paragraph styles, fonts, sizes, bold, italic, colours, highlight, links, alignment and line spacing.
- Type / for a menu of blocks: headings, lists, checklists, quotes, code, images, LaTeX equations and more.
- A smooth text cursor, and a pencil button to rename a page so the title never changes by accident.
- Zoom with pinch, Ctrl+scroll (it stays on the spot under the mouse) or Ctrl +/−.
- Notebooks and folders are real folders in Documents\Quill, and each page is a .quillnote file. Changes in File Explorer show up straight away, with a picture of each page as its thumbnail and in the preview pane.
- Handwriting is searchable. Import Markdown and PDFs (pick the pages you want). Export to PDF or Markdown with drawings as pictures.
- Automatic daily backups to any folder you choose. Nothing leaves your PC.
- A Home page with your writing statistics, recent notes, this changelog and a feedback form that emails the developer.
- Light and dark themes that switch instantly.
- Quill shows its version in Settings and lets you know when a newer release is out.
- Free and open source under the GNU GPL v3.0.
