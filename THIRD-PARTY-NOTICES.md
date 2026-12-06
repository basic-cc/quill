# Third-party notices

Quill itself is licensed under the GNU General Public License v3.0 (see `LICENSE`). Builds bundle the components
below, each under its own license. All are compatible with distributing Quill under the GPL-3.0; the Microsoft
runtime components are covered by the additional permission in the README's License section.

| Component | Used for | License |
| --- | --- | --- |
| .NET runtime and libraries (incl. Microsoft.Data.Sqlite, System.Security.Cryptography.Pkcs) | App runtime, database access | MIT |
| SQLitePCLRaw / SQLite | Search index and legacy database | Apache-2.0 / public domain |
| Windows App SDK (WinUI 3) | User interface | Microsoft Software License Terms (redistributable runtime) |
| Win2D (Microsoft.Graphics.Win2D) | Ink rendering | Microsoft Software License Terms for the NuGet binaries (source is MIT) |
| SkiaSharp / Skia | Page previews, math rendering | MIT / BSD-3-Clause |
| PDFsharp | PDF import and export | MIT |
| CSharpMath | LaTeX math rendering | MIT |
| Latin Modern Math and other math fonts embedded in CSharpMath | Typesetting equations | GUST Font License and SIL Open Font License |
| Lucide icons | Toolbar icons (details below) | ISC (some icons MIT, from Feather) |

Fonts on the website are loaded from Google Fonts (SIL Open Font License) and are not part of the app.

## Lucide icons

The ink toolbar's and formatting bar's outline icons (`src/Quill.App/Ink/Icons.cs`) are path data from
[Lucide](https://lucide.dev) (lucide-static 1.87.0 and 1.88.0).

ISC License

Copyright (c) 2026 Lucide Icons and Contributors

Permission to use, copy, modify, and/or distribute this software for any
purpose with or without fee is hereby granted, provided that the above
copyright notice and this permission notice appear in all copies.

THE SOFTWARE IS PROVIDED "AS IS" AND THE AUTHOR DISCLAIMS ALL WARRANTIES
WITH REGARD TO THIS SOFTWARE INCLUDING ALL IMPLIED WARRANTIES OF
MERCHANTABILITY AND FITNESS. IN NO EVENT SHALL THE AUTHOR BE LIABLE FOR
ANY SPECIAL, DIRECT, INDIRECT, OR CONSEQUENTIAL DAMAGES OR ANY DAMAGES
WHATSOEVER RESULTING FROM LOSS OF USE, DATA OR PROFITS, WHETHER IN AN
ACTION OF CONTRACT, NEGLIGENCE OR OTHER TORTIOUS ACTION, ARISING OUT OF
OR IN CONNECTION WITH THE USE OR PERFORMANCE OF THIS SOFTWARE.

Some Lucide icons are derived from [Feather](https://feathericons.com) (MIT License, Copyright (c) 2013-2023 Cole Bemis).
