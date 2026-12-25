# Changelog

What's new in Quill, newest first. This file is built into the app and shown in the Changelog widget on the Home page,
so write entries for people using Quill: one `## date · title` heading per change, then short bullets.

## 2026-12-25 · v1.2.0
- Version 1.2.0 has everything from here down to v1.1.0.

## 2026-12-25 · Smoother page wheel
- The page wheel turns smoothly while you scroll through your pages. It used to stop for a moment each time a page opened.
- Scroll quickly past several pages and only the one you stop on is opened, which takes much less work. Its title is on the wheel all the way.

## 2026-12-25 · Write over text stands out
- The pen bar's write-over-text button is now orange on an orange background while it's on, so you can tell at a glance that the pen will write on top of text. It looks the same as before when you write only in drawing areas.

## 2026-12-25 · Title and date off the page
- New switch in **Settings → General**: **Title and date in the top left corner**. It takes the title and date off the page and shows them at the top left, beside the formatting bar. Exports still start with the title.
- To change it for one page, right-click it in the sidebar, or press its **⋯**, and choose **Move title to the corner (This document only)**.

## 2026-12-25 · A short tour
- Quill shows you around the first time you open it: eight quick stops with small animations, each pointing at the real button. It covers writing next to and over text, dragging ink with its text, the buttons in writing areas, Markdown and slash commands, PDFs and flipping through pages.
- **Skip** or Esc ends it at any point. To see it again, open **⚙ Settings → Tour**.

## 2026-12-25 · Page view
- A note can now sit on separate sheets of paper, like Google Docs, numbered at the bottom with gaps between them. A paragraph that doesn't fit at the bottom of a sheet moves to the top of the next one, and a drawing goes on there, split between two lines of writing where it can be. Pageless, one continuous canvas, is still the default.
- Pen strokes stay on one sheet: a stroke stops at the edge of the sheet it started on.
- A note in page view exports to PDF with the same pages you see. Its text has the size it has on screen, a little smaller than in a pageless note's PDF.
- Pick it for one note from its **…** menu in the sidebar (**Switch to paged (This document only)**), or for every note in **Settings → General → Page layout**.
- In a PDF export, a heading no longer ends a page on its own: it moves to the next page with the text below it. The page dividers follow.

## 2026-12-25 · Undo a deleted page in one press
- After you select everything on a page and delete, cut or type over it, Ctrl+Z brings every line back together with the first one. Before, only the first line came back at first, and the rest took more presses.
- Bringing back a long page is about four times faster.

## 2026-12-25 · Text colours survive a switch between light and dark
- Switching between light and dark with a page open turned coloured text on it back to plain, and saved it that way. Colours now stay.

## 2026-12-25 · Safer notes
- If a page can't be saved because another app has its file locked, and you switch pages or close Quill, your changes are kept as a separate page called "(unsaved changes)". Before, they were lost.
- A damaged page file no longer stops Quill from opening.
- Quill closing or the PC losing power while a page is being renamed can't make the page disappear. Pages that went missing this way come back.
- Backups were empty if you chose a backup folder that has your notes folder inside it. Now they hold all your notes. If you chose one like that, press **Back up now** once.
- If another app has a page locked during a backup, Quill tells you and keeps your older backups.
- A damaged backup is refused before any of your notes change.

## 2026-12-25 · Smaller and quicker to start
- Quill takes up about a quarter less disk space, and its window shows sooner.
- Scrolling and zooming a long page takes less work, so it's smoother.

## 2026-12-25 · Fewer crashes when typing fast
- Fixed a crash when a burst of keys opened a block's menu (the grip beside a line) many times in a row.

## 2026-12-25 · Page number and zoom in one place
- "Page 2 out of 5" moved from the title bar to the bottom right, in the same pill as the zoom level.
- The zoom level shows while you scroll or zoom. When you stop, it hides and the pill turns more see-through, with the page number still there.

## 2026-12-25 · Simpler Settings
- Settings is shorter: most options no longer have a description under their name.
- The Home layout option is gone from Settings. To put every widget back in its first place, choose **Reset layout** in any widget's ⋯ menu.

## 2026-12-25 · Drawings over text in Markdown exports
- Markdown exports now keep what you drew or wrote over text, as separate pictures below that text. Before, it was left out.
- The export window warns you when this applies, and its text is shorter.

## 2026-12-25 · Page dividers
- Turn on **Show page dividers** in the toolbar's ⋯ menu to see a dashed line across the window, with the page number, wherever a new page starts when you export to PDF. It's off by default.
- While the dividers are on, the page count in the title bar matches them.

## 2026-12-25 · Text starts at size 11, and always shows at its real size
- Normal text, lists and quotes now start at size 11 instead of 15, in the notes you already have too. Sizes you picked yourself stay, except 15, which was saved as the normal size. Headings, titles, code and PDF exports keep their sizes.
- Text you had just opened or imported could look smaller than text you'd edited, even though both had the same font size. Now they match.

## 2026-12-25 · See what's new before you update
- The "Update available" bar has a **See what's new** link that opens the release notes on GitHub, instead of a description that got cut off.

## 2026-12-24 · Floating sidebar and page thumbnails
- The sidebar is now a floating panel. The button at the top left still hides it and brings it back.
- Point at the sidebar and it stretches out a little, with an arrow on its right edge. Click the arrow or any empty part of it to open your notebooks across the whole window, with a preview thumbnail for every page. Press Esc to go back.
- With the sidebar hidden, point near the left edge and a page wheel turns into view. Scroll with the mouse wheel or touchpad, or drag the wheel, to flip through the folder's pages, or click one to open it. The next page fills with colour as you get closer to it. Keep going to reach the notebook's other folders, whose names show between their pages.
- Prefer something simpler than the wheel? Settings can show the sidebar panel at the left edge instead. Scrolling goes through your pages there too, and the next page fills with colour as you get closer to it.
- With the pen bar docked on the left, the wheel opens to the right of it and the panel to the left, so you can always reach it.

## 2026-12-24 · Steadier with lots of input
- Handwriting is read in the background, one line at a time, and only the lines you changed. Reading it is the likely cause of a crash while writing with the pen.
- Fixed Quill freezing for good when you deleted a blank line right below a drawing, picture or divider (with the Delete key or the block's menu).
- Undoing pen strokes after typing above a drawing no longer replaces the wrong lines, which could lose text or show the drawing twice.
- Holding Enter or Backspace no longer makes the window freeze while Quill catches up, and adding lines to a long page is faster.
- Closing Quill saves first and then stops straight away, which fixes a crash on closing. The last letters typed just before closing are kept.
- Pressing a menu item twice quickly no longer logs an error about two dialogs.

## 2026-12-24 · Export imported PDF pages, with your writing
- The … menu on an imported PDF page now has **Export this page as PDF** and **Export PDF pages**, which lets you tick the pages you want. It only lists the pages that came in with that one, even if the note has other PDFs in it.
- Your handwriting is included, and pages keep their original size.
- Text in imported PDFs can still be selected and searched in PDFs you export, both single pages and whole notes. This works for PDFs you import from now on; import an older one again to get it.
- When you export a whole note, each PDF page stays on one page instead of being cut across two.
- Resize PDF pages: press the resize button on a page and drag its corner, then choose **Apply to this page only** or **Apply to all pages**. The page stays centered and your writing scales with it. It takes the place of Trim, which is still in the right-click menu.
- **Add page below** on a PDF page adds a blank page of the same size, for more notes. It exports along with the PDF.
- Writing near the end of a PDF page no longer adds empty space below it.
- The buttons on a PDF page are easy to see in dark mode too.
- Importing a file or picking a search result while on Home now opens the note, instead of leaving you on Home.

## 2026-12-24 · Page name and number in the title bar
- The open page's name shows next to Quill at the top left.
- The top right shows where you are, such as "Page 2 out of 5". Imported PDFs count the PDF's pages; other notes count US Letter pages, the size PDF export uses.
- A page's title no longer sometimes wraps into a narrow column on the left.

## 2026-12-21 · One click for a new page
- The New button is now **New page** and makes a page with a single click.
- New notebook and New folder moved to the arrow beside it, together with Import PDF and Import Markdown.

## 2026-12-24 · The toolbar stays open while you write
- The drawing toolbar no longer shrinks by itself while you write, and the setting for it is gone. You can still tap the grip to shrink it yourself.

## 2026-12-21 · Shorter ⋯ menu on the toolbar
- The toolbar's ⋯ menu now only has settings. The actions at the bottom are gone from it, but each one still has its usual place: select ink for To text and Delete, use + on the toolbar to import a PDF or Markdown into the page, and press `?` or F1 for keyboard shortcuts.

## 2026-12-15 · Select text across blocks
- Drag with the mouse or pen from one block into others to select text across all of them, like in a document.
- Ctrl+A selects the text of the whole page, not just one block.
- Copy, cut, delete or type over a selection that spans blocks. Ctrl+Z puts the blocks back.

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
