# Quill stress tests

Starts the real `Quill.exe` and uses it the way a person would, with the keyboard, the mouse and a simulated pen,
looking for crashes, hangs and lost work. Every step is checked against what Quill saved to disk.

## Run it in the cloud (free)

**Actions → Stress test → Run workflow.** It builds Quill for x64 (Intel / AMD, like most Surface Pro models) on a
GitHub-hosted Windows machine and runs the tests there. The workflow only runs when started by hand; it isn't part of
the build on every push or pull request.

| Input | Default | |
| --- | --- | --- |
| Minutes of random actions | 15 | After the scripted scenarios. Up to about 120. |
| Rounds | 2 | Times to run the scripted scenarios. |
| Seed | new each run | The run's summary shows the seed. Enter it again to repeat the same random actions. |
| Only | all | Comma-separated scenario names, e.g. `pen-writing,write-over-text`. |
| Mouse ink | off | Draw with the mouse instead of the simulated pen. |

The run's summary page shows a table of every step. The **stress-results** artifact has:

- `results.md` / `results.json`: what passed and what didn't
- `screenshots/`: the screen at each failure, at startup, every few minutes of random actions, and at the end
- `quill-logs/`: Quill's crash logs (`crash-*.log`, the same reports as Settings → Crash logs) and `quill.log`
- `dumps/`: Windows crash dumps of `Quill.exe`, if it closed
- `actions.log`: every action in order, with times, to line up with a crash log
- `exports/`: the PDFs and Markdown files the tests exported
- `data/`: the test notes folder, to open in Quill (set `QUILL_DATA` to it)
- `ui-tree.txt`: Quill's window as UI Automation sees it, for fixing the tests

A run fails when Quill closes, stops responding for 30 seconds, writes a crash log, or a check fails.

## What it does

Scripted scenarios, each round:

| Name | What |
| --- | --- |
| `create-page` | New page button and the menu beside it (notebook, folder, imports), title, text with `#` heading, bullets, checklist, quote and a ```` ``` ```` code block |
| `recognition` | Reads handwriting for a minute with Quill's own reader on a busy PC, in a process of its own; it must not crash |
| `fast-enter` | Type lines with Enter right after the last key, like a fast typist; every line must be saved |
| `pen-writing` | Handwriting below the text, which opens a drawing area |
| `write-over-text` | Write over text on: underline, strike through and circle text; then edit the text underneath |
| `zoom` | Ctrl+=, Ctrl+wheel, Ctrl+−, Ctrl+0, writing and typing while zoomed |
| `drag-blocks` | Drag blocks by their grip, and a writing area by its grip |
| `eraser-and-lasso` | Pen eraser end (or the eraser tool), Select tool lasso + Delete, Ctrl+Z |
| `undo-redo` | Bursts of Ctrl+Z and Ctrl+Y |
| `slash-menu` | `/` commands and a `$$` equation |
| `delete-blank-line` | Delete on a blank line below a divider (used to freeze Quill for good) |
| `undo-after-typing` | Undoing a stroke after typing above the drawing changes only the drawing |
| `select-all-undo` | Select everything on a page with lists, formatting and drawings, then delete, cut or type over it: Ctrl+Z brings back every line, looking the same. Also switches Windows between light and dark (and back to light), which must not change the page |
| `title` | A long title stays on one line after a short one, and the title bar shows the open page's name. The pill at the bottom shows "Page x out of y", with the zoom level only while scrolling or zooming |
| `title-place` | Move the title and date to the top left corner, for one page from its … menu and for all in Settings, rename there, narrow the window, and move them back; ink over text must not move |
| `navigate` | Switch pages from the sidebar, Settings, the notebook explorer |
| `text-size` | Import the same text twice, edit one copy, and check both show at the same size, also after opening the page again |
| `export-pdf` | Export the page and the whole notebook as PDF through the Save As dialog |
| `page-dividers` | Turn on **Show page dividers** (off by default) and compare the page count at the bottom with an exported PDF |
| `page-view` | Switch a note to page view from its sidebar menu (**Switch to paged (This document only)**): it sits on numbered sheets, **Show page dividers** is greyed out, the file keeps the choice, and a pen stroke drawn across the gap between two sheets stops at the first one's edge. Pageless takes it all away again. Then **Settings → Page layout → Page** makes a new note open on paper while the pageless one stays pageless |
| `page-view-pen` | Pen strokes from one sheet of paper towards the next, down and up, stay on their sheet, and one between two sheets writes nothing. A drawing taller than a page is split over two sheets, writing on its second part is saved in the right place, and Pageless and back leaves the ink alone |
| `page-view-stress` | Page view under load: 50 lines typed fast, drawings, two pictures and a 2-page PDF on paper, scrolling, zooming out and in (writing while zoomed), then switching Page / Pageless ten times in quick succession, also while typing. Nothing may be lost, the file must say page view, the sheets must be numbered in order with the page number agreeing, and a PDF export must have the same number of pages |
| `pdf-pages` | Import a PDF as a note and a second one into it, write on a page, resize all its pages and one page, undo, add a blank page, export that page and all pages of its PDF from its More menu, then the whole note |
| `export-markdown` | Export the page as Markdown through the folder picker |
| `big-page` | 70+ lines of mixed blocks and handwriting, scrolling |
| `scroll-over` | Mouse wheel, touchpad and finger scroll the page over text, writing over text, drawing areas and their edges and buttons, also right after the pen was there |
| `restart` | Close Quill, check every page opens and exports (PDF and Markdown), reopen, check the text is back |
| `tour` | The tour from Settings, every step in light, dark and a small window, with a picture of each; keys pressed on it stay out of the page |
| `kill-while-saving` | Quill killed 8 times just as it saves: nothing already saved is gone |
| `two-windows` | Two Quill windows typing in the same page: every word ends up in a page |
| `locked-page` | Typing in a page whose file another app has locked, then switching page or closing: the text is kept |
| `save-pauses` | Typing with stops long enough to save, then the same with the page's file locked: the window answers within half a second, and everything typed is saved once the file is free. The log shows the longest wait of each |
| `damaged-pages` | Empty, blanked, cut-off and wrong page files: Quill opens, the other pages work, and the damaged files aren't touched |
| `burst` | Too much input at once, 12 seconds each: Enter and Backspace held, keys mashed, undo and redo, select-all-and-type, wheel and zoom, then keys, wheel and pen all together. The log shows how long Quill's UI thread took to answer and how long it went on working afterwards; more than 10 seconds fails. Single ones run by name: `burst-hold-enter`, `burst-hold-backspace`, `burst-many-enters`, `burst-mash-keys`, `burst-undo-redo`, `burst-select-type`, `burst-wheel-zoom`, `burst-pen-keys`, `burst-pen-pauses` and `burst-pen-only` (90 seconds each), `burst-pen-wheel`, `burst-everything`, `burst-everything-over-text` |
| `perf` | Not a test but measurements, only run by name and on its own: install size, startup, memory, and what typing, new lines, scrolling and zooming cost on a short, a long and a hand-written page. Put a branch or commit (in full) in the workflow's `compare` box, or pass `--compare <other Quill.exe>`, to measure two versions in turns on the same machine |
| `perf-wheel` | The same kind of measurements for the page wheel, with a touchpad and a mouse: how many different pictures of it reach the screen a second, its longest freeze, and what turning it costs. Also only by name and on its own, and `compare` works too |

Then `chaos`: random typing, Markdown shortcuts, keys, pen, eraser, lasso (delete, copy, paste, move), tools, write over
text, zoom, scrolling, undo, dragging, page switching, new pages, slash commands, copy and paste, window resizing.
Each minute of it is reported as its own step.

## The simulated pen

A cloud machine has no pen. The tests use Windows' synthetic pointer injection, which reaches Quill through the
same path as a real pen: hover, pressure, the eraser end and the barrel button. If that doesn't reach Quill, the run
switches to drawing with the mouse (Quill's "Draw with mouse and touch") and says so in the summary. How the pen
*feels* (latency, smoothing, palm rejection) still needs a real pen on a Surface.

## Run it on your own PC

Quill takes over the mouse and keyboard while it runs, so leave the PC alone.

```
dotnet publish src/Quill.App/Quill.App.csproj -c Release -p:Platform=x64 -o artifacts/Quill-x64
dotnet run -c Release --project tests/Quill.StressTests -- --app artifacts/Quill-x64/Quill.exe --minutes 5
```

`--help` lists the options. The tests use their own notes folder (`stress-results/data`), never your notes.

## How Quill helps

- `QUILL_DATA` points Quill at the test notes folder (and its crash logs at `QUILL_DATA\logs`).
- `QUILL_UI_TEST=1` stops Quill opening exported PDFs in a viewer and showing the update banner.
- Automation ids (`NewButton`, `NewMenuButton`, `SettingsButton`, `PageTitle`, `ParagraphStyle`, `PagePosition`, `PageScroll`, `TextBlock`, `ZoomPill`, `Tool<name>`,
  `WriteOverTextButton`) let the tests find things without relying on wording.
