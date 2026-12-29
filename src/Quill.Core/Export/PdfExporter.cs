using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;
using Quill.Core.Ink;
using Quill.Core.Model;

namespace Quill.Core.Export;

/// <summary>
/// Where a new PDF page starts in a note: at a block (index in <see cref="Page.Blocks"/>), and how far into it if the
/// block is split. <paramref name="Char"/> is the first character of the text that moves to the new page, and
/// <paramref name="InkY"/> how far down a drawing area is cut (DIPs). Both are 0 when the whole block moves.
/// </summary>
public readonly record struct PdfBreak(int Block, int Char, double InkY);

/// <summary>
/// Vector PDF export (US Letter). Text is real, selectable text; ink is drawn as vector strokes.
/// A page, a whole section or a whole notebook goes into one PDF, each Quill page starting on a new PDF page.
/// Imported PDF pages keep their own text and vector drawing (see <see cref="PdfPageSource"/>).
/// "Write over text" ink is drawn on top of the text it was written over (see <see cref="OverTextInk"/>).
/// </summary>
public sealed class PdfExporter
{
    private const double PageW = 612, PageH = 792, Margin = 54;
    private const double ContentW = PageW - 2 * Margin;
    private static readonly double InkScale = ContentW / PageLayout.ContentWidth;

    /// <summary>One export or <see cref="PageBreaks"/> at a time: they share PDFsharp's fonts.</summary>
    private static readonly object Gate = new();

    private readonly Library _library;

    static PdfExporter() => QuillFontResolver.EnsureRegistered();

    public PdfExporter(Library library) => _library = library;

    public void ExportPage(Page page, string file) => Export(new[] { (page, Breadcrumb(page)) }, file, page.DisplayTitle);

    /// <summary>
    /// Where <see cref="ExportPage"/> would start each new PDF page after the first. Runs the same layout as the export,
    /// so the two always agree, without writing a file.
    /// </summary>
    public IReadOnlyList<PdfBreak> PageBreaks(Page page)
    {
        lock (Gate)
        {
            using var source = new PdfPageSource(_library);
            using var doc = NewDocument("");
            var writer = new Writer(doc, _library, source, IsPaged(page), layoutOnly: true);
            writer.WritePage(page, Breadcrumb(page));
            return writer.Breaks;
        }
    }

    /// <summary>The note shows in page view: its own choice, or the default in Settings.</summary>
    private bool IsPaged(Page page) => page.Paged ?? _library.Store.GetSetting(PageLayout.PagedSetting) == "page";

    public void ExportSection(Section section, string file)
    {
        var nb = _library.Store.GetNotebooks().FirstOrDefault(n => n.Id == section.NotebookId);
        var pages = _library.Store.GetPages(section.Id)
            .Select(p => _library.Store.LoadPage(p.Id)).OfType<Page>()
            .Select(p => (p, $"{nb?.Title} › {section.Title}"));
        Export(pages, file, section.Title);
    }

    public void ExportNotebook(Notebook notebook, string file)
    {
        var pages = new List<(Page, string)>();
        foreach (var s in _library.Store.GetSections(notebook.Id))
            foreach (var h in _library.Store.GetPages(s.Id))
                if (_library.Store.LoadPage(h.Id) is { } p) pages.Add((p, $"{notebook.Title} › {s.Title}"));
        Export(pages, file, notebook.Title);
    }

    /// <summary>
    /// Exports just these imported PDF pages of a note, one per PDF page and at their original size, with the
    /// handwriting on them (their own ink and any "write over text" ink over them). A page grows to take in ink
    /// beside or below it.
    /// </summary>
    public void ExportPdfPages(Page page, IReadOnlyList<Block> blocks, string file, string title)
    {
        lock (Gate) WritePdfPages(page, blocks, file, title);
    }

    private void WritePdfPages(Page page, IReadOnlyList<Block> blocks, string file, string title)
    {
        using var source = new PdfPageSource(_library);
        using var doc = NewDocument(title);
        var over = InkOver(page);
        foreach (var b in blocks)
        {
            double width = PdfPageSize.Width(b), pageLeft = PdfPageSize.Left(b);
            var height = source.Aspect(b) * width;
            if (height <= 0) height = PageLayout.InkHeight(b);
            var ink = b.Strokes.Concat(over.GetValueOrDefault(b.Id) ?? []).Where(s => s.Points.Count > 0).ToList();
            double left = pageLeft, top = 0, right = pageLeft + width, bottom = height;
            if (ink.Count > 0)
            {
                const double around = 8;
                var r = InkGeometry.Bounds(ink);
                if (r.X < left) left = r.X - around;
                if (r.Y < 0) top = r.Y - around;
                if (r.Right > right) right = r.Right + around;
                if (r.Bottom > bottom) bottom = r.Bottom + around;
            }
            var scale = (source.PointWidth(b) ?? PageW) / width;
            var p = doc.AddPage();
            p.Width = XUnit.FromPoint((right - left) * scale);
            p.Height = XUnit.FromPoint((bottom - top) * scale);
            using var g = XGraphics.FromPdfPage(p);
            g.ScaleTransform(scale);
            g.TranslateTransform(-left, -top);
            source.Draw(g, b, new XRect(pageLeft, 0, width, height));
            foreach (var s in ink) Writer.DrawStroke(g, s);
        }
        Save(doc, file);
    }

    /// <summary>Copies of the "write over text" ink over each drawing area (by block id), in the area's own coordinates.</summary>
    private static Dictionary<string, List<Stroke>> InkOver(Page page)
    {
        var result = new Dictionary<string, List<Stroke>>();
        if (page.Annotations.Count == 0) return result;
        const double margin = 4; // above and below a drawing area in the editor
        var heights = page.Blocks.Select(b => b.Type == BlockType.Ink ? PageLayout.InkHeight(b) + 2 * margin : 28).ToList();
        var slots = OverTextInk.EditorSlots(page, heights, 1);
        foreach (var (stroke, anchor) in OverTextInk.Place(page, slots))
        {
            if (anchor.Block < 0 || page.Blocks[anchor.Block].Type != BlockType.Ink) continue;
            // Ink over the page title sits above the first block: it belongs to the title, not to a PDF page under it.
            if (anchor.Block == 0 && anchor.Beyond < 0) continue;
            var copy = stroke.Clone();
            InkGeometry.Translate(copy, 0, -(float)(slots[anchor.Block].Top + margin));
            var id = page.Blocks[anchor.Block].Id;
            if (!result.TryGetValue(id, out var list)) result[id] = list = [];
            list.Add(copy);
        }
        return result;
    }

    private string Breadcrumb(Page page)
    {
        var s = _library.Store.GetSection(page.SectionId);
        if (s is null) return "";
        var nb = _library.Store.GetNotebooks().FirstOrDefault(n => n.Id == s.NotebookId);
        return $"{nb?.Title} › {s.Title}";
    }

    private void Export(IEnumerable<(Page Page, string Crumb)> pages, string file, string title)
    {
        lock (Gate) Write(pages, file, title);
    }

    private void Write(IEnumerable<(Page Page, string Crumb)> pages, string file, string title)
    {
        using var source = new PdfPageSource(_library);
        using var doc = NewDocument(title);
        var any = false;
        foreach (var (page, crumb) in pages)
        {
            new Writer(doc, _library, source, IsPaged(page)).WritePage(page, crumb);
            any = true;
        }
        if (!any) new Writer(doc, _library, source, paged: false).WritePage(new Page { Title = title }, "");
        Save(doc, file);
    }

    private static PdfDocument NewDocument(string title)
    {
        var doc = new PdfDocument();
        doc.Info.Title = title;
        doc.Info.Creator = "Quill";
        return doc;
    }

    private static void Save(PdfDocument doc, string file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
        doc.Save(file);
    }

    /// <summary>Lays out one Quill page across as many PDF pages as needed.</summary>
    private sealed class Writer
    {
        private readonly PdfDocument _doc;
        private readonly Library _library;
        private readonly PdfPageSource _source;
        /// <summary>Drawing areas shrunk to fit a page: their left edge and scale (others are at Margin and InkScale).</summary>
        private readonly Dictionary<Block, (double Left, double Scale)> _shrunk = new();
        private readonly bool _layoutOnly;
        /// <summary>
        /// The note is in page view, so its PDF pages are the sheets on screen: text has its size on screen, a
        /// paragraph isn't split over two pages, and a drawing is cut between the lines of writing where possible.
        /// </summary>
        private readonly bool _paged;
        private XGraphics? _g;
        private double _y;

        /// <summary>What is being written, for <see cref="Breaks"/>: block -1 is the note's title.</summary>
        private PdfBreak _at = new(-1, 0, 0);
        /// <summary>Where each PDF page after the first starts.</summary>
        public List<PdfBreak> Breaks { get; } = new();

        // Ink over text is placed by "distance": how far down the page's content we are, not counting the unused
        // space left at the bottom of a PDF page before a break. Each PDF page records the distance at its top.
        private readonly List<(PdfPage Page, double Start)> _pages = new();
        private double _pageStart;
        private double Distance => _pageStart + (_y - Margin);

        private static readonly XFont Body = new(QuillFontResolver.Sans, 11);
        private static readonly XFont BodyBold = new(QuillFontResolver.Sans, 11, XFontStyleEx.Bold);
        private static readonly XFont Title = new(QuillFontResolver.Sans, 24, XFontStyleEx.Bold);
        private static readonly XFont H1 = new(QuillFontResolver.Sans, 19, XFontStyleEx.Bold);
        private static readonly XFont H2 = new(QuillFontResolver.Sans, 15, XFontStyleEx.Bold);
        private static readonly XFont H3 = new(QuillFontResolver.Sans, 12.5, XFontStyleEx.Bold);
        private static readonly XFont Small = new(QuillFontResolver.Sans, 8.5);
        private static readonly XFont Mono = new(QuillFontResolver.Mono, 9.5);
        private static readonly XFont Italic = new(QuillFontResolver.Sans, 11, XFontStyleEx.Italic);
        private static readonly XFont TitleBlock = new(QuillFontResolver.Sans, 22);
        private static readonly XFont Subtitle = new(QuillFontResolver.Sans, 13.5);

        /// <param name="paged">Lay the note out as page view shows it.</param>
        /// <param name="layoutOnly">Only <see cref="Breaks"/> is wanted: skips drawing imported PDF pages.</param>
        public Writer(PdfDocument doc, Library library, PdfPageSource source, bool paged, bool layoutOnly = false)
        {
            _paged = paged;
            _layoutOnly = layoutOnly;
            _source = source;
            _doc = doc;
            _library = library;
        }

        private XGraphics G => _g!;
        private const double Bottom = PageH - Margin;

        private void NewPage()
        {
            var start = _pages.Count == 0 ? 0 : Distance;
            if (_pages.Count > 0) Breaks.Add(_at);
            _g?.Dispose();
            var p = _doc.AddPage();
            p.Width = XUnit.FromPoint(PageW);
            p.Height = XUnit.FromPoint(PageH);
            _g = XGraphics.FromPdfPage(p);
            _y = Margin;
            _pageStart = start;
            _pages.Add((p, start));
        }

        private void Ensure(double height)
        {
            if (_y + height > Bottom && _y > Margin + 1) NewPage();
        }

        public void WritePage(Page page, string crumb)
        {
            NewPage();
            if (!string.IsNullOrWhiteSpace(crumb))
            {
                G.DrawString(crumb, Small, XBrushes.Gray, new XRect(Margin, _y, ContentW, 12), XStringFormats.TopLeft);
                _y += 16;
            }
            WriteWrapped(page.DisplayTitle, _paged ? PagedTitle : Title, XBrushes.Black, Margin, ContentW, 1.2);
            G.DrawString(page.UpdatedAt.ToLocalTime().ToString("dddd, MMMM d, yyyy"), Small, XBrushes.Gray,
                new XRect(Margin, _y, ContentW, 12), XStringFormats.TopLeft);
            _y += _paged ? 18 : 22;

            int number = 0;
            var blocksStart = Distance;
            var spans = new List<(double Start, double End)>(page.Blocks.Count);
            for (var i = 0; i < page.Blocks.Count; i++)
            {
                var b = page.Blocks[i];
                number = b.Type == BlockType.Numbered ? number + 1 : 0;
                var start = Distance;
                _at = new PdfBreak(spans.Count, 0, 0);
                // A heading goes to the next page with what follows it, rather than end a page on its own.
                if (HeadingFont(b) is not null) Ensure(KeepWithNext(page.Blocks, i));
                WriteBlock(b, number);
                spans.Add((start, Distance));
            }
            _g?.Dispose();
            _g = null;
            WriteInkOverText(page, spans, blocksStart);
        }

        /// <summary>Draws the page's write-over-text ink over the blocks it was written on, once they are all laid out.</summary>
        private void WriteInkOverText(Page page, List<(double Start, double End)> spans, double blocksStart)
        {
            if (page.Annotations.Count == 0) return;
            var slots = OverTextInk.EditorSlots(page, spans.Select(sp => sp.End - sp.Start).ToList(), InkScale);
            var byPage = new Dictionary<int, List<(Stroke Stroke, double Y, double Left, double Scale)>>();
            foreach (var (stroke, anchor) in OverTextInk.Place(page, slots))
            {
                double middle;
                var (left, scale) = (Margin, InkScale);
                if (anchor.Block < 0)
                    middle = blocksStart + (OverTextInk.MiddleY(stroke) - OverTextInk.EstimatedBlocksTop) * InkScale;
                else
                {
                    var (start, end) = spans[anchor.Block];
                    middle = start + (end - start) * anchor.Fraction + anchor.Beyond * InkScale;
                    if (_shrunk.TryGetValue(page.Blocks[anchor.Block], out var fit)) (left, scale) = fit;
                }
                var (index, y) = Locate(middle);
                if (!byPage.TryGetValue(index, out var list)) byPage[index] = list = new();
                list.Add((stroke, y, left, scale));
            }
            foreach (var (index, strokes) in byPage)
            {
                using var g = XGraphics.FromPdfPage(_pages[index].Page, XGraphicsPdfPageOptions.Append);
                foreach (var (stroke, y, left, scale) in strokes)
                {
                    var state = g.Save();
                    // Editor column x -> PDF x; the stroke's middle lands on y, keeping its shape at the export scale.
                    g.TranslateTransform(left, y - OverTextInk.MiddleY(stroke) * scale);
                    g.ScaleTransform(scale);
                    DrawStroke(g, stroke);
                    g.Restore(state);
                }
            }
        }

        /// <summary>The font of a heading-like block (title, subtitle, headings), or null for any other block.</summary>
        private static XFont? HeadingFont(Block b) => b.Type switch
        {
            BlockType.Title => TitleBlock,
            BlockType.Subtitle => Subtitle,
            BlockType.Heading1 => H1,
            BlockType.Heading2 => H2,
            BlockType.Heading3 => H3,
            _ => null,
        };

        /// <summary>Height of a heading's own lines and spacing, as <see cref="WriteBlock"/> lays it out.</summary>
        private double HeadingHeight(Block b, XFont font)
        {
            if (_paged) return PagedHeight(b);
            var (factor, space) = b.Type switch
            {
                BlockType.Title => (1.2, 12.0),
                BlockType.Subtitle => (1.3, 4.0),
                BlockType.Heading1 => (1.25, 12.0),
                BlockType.Heading2 => (1.25, 9.0),
                _ => (1.25, 6.0),
            };
            return Math.Max(1, Wrap(b.Text, font, ContentW).Count()) * font.Height * factor + space;
        }

        /// <summary>
        /// Room needed on this page to start the heading at <paramref name="index"/>: the heading, any headings right
        /// under it, and the first two lines of what comes next (a few lines' worth for a drawing or picture).
        /// </summary>
        private double KeepWithNext(List<Block> blocks, int index)
        {
            var height = 0.0;
            var i = index;
            for (; i < blocks.Count && HeadingFont(blocks[i]) is { } font; i++) height += HeadingHeight(blocks[i], font);
            if (i >= blocks.Count) return height;
            var next = blocks[i];
            if (_paged && HasPagedText(next) && PagedHeight(next) is var whole && height + whole <= Bottom - Margin) return height + whole;
            var lines = next.IsText ? Math.Min(2, Math.Max(1, Wrap(next.Text, Body, ContentW).Count())) : 3;
            return height + lines * Body.Height * 1.4;
        }

        /// <summary>The PDF page (index into this Quill page's PDF pages) and y for a content distance.</summary>
        private (int Page, double Y) Locate(double distance)
        {
            int i = 0;
            while (i + 1 < _pages.Count && _pages[i + 1].Start <= distance) i++;
            return (i, Margin + distance - _pages[i].Start);
        }

        // ---- page view: text as big as it is on screen (see TextBlockView's styles), at the scale ink is drawn at.

        private static XFont PagedFont(double pixels, XFontStyleEx style = XFontStyleEx.Regular, string family = QuillFontResolver.Sans) =>
            new(family, pixels * InkScale, style);

        private static readonly XFont PagedTitle = PagedFont(34, XFontStyleEx.Bold);
        private static readonly XFont PagedBody = PagedFont(11 * 96 / 72.0);
        private static readonly XFont PagedQuote = PagedFont(11 * 96 / 72.0, XFontStyleEx.Italic);
        private static readonly XFont PagedCode = PagedFont(13, family: QuillFontResolver.Mono);
        private static readonly XFont PagedTitleBlock = PagedFont(32 * 96 / 72.0);
        private static readonly XFont PagedSubtitle = PagedFont(19 * 96 / 72.0);
        private static readonly XFont PagedH1 = PagedFont(28 * 96 / 72.0, XFontStyleEx.Bold);
        private static readonly XFont PagedH2 = PagedFont(22 * 96 / 72.0, XFontStyleEx.Bold);
        private static readonly XFont PagedH3 = PagedFont(18 * 96 / 72.0, XFontStyleEx.Bold);

        /// <summary>Blocks <see cref="WritePagedText"/> writes. Equations are pictures, laid out the same either way.</summary>
        private static bool HasPagedText(Block b) => b.IsText && b.Type != BlockType.Math;

        /// <summary>A text block in page view: its font, the space above and below, and where its lines start.</summary>
        private static (XFont Font, double Above, double Below, double Left, double LineHeight) PagedStyle(Block b)
        {
            var font = b.Type switch
            {
                BlockType.Title => PagedTitleBlock,
                BlockType.Subtitle => PagedSubtitle,
                BlockType.Heading1 => PagedH1,
                BlockType.Heading2 => PagedH2,
                BlockType.Heading3 => PagedH3,
                BlockType.Quote => PagedQuote,
                BlockType.Code => PagedCode,
                _ => PagedBody,
            };
            double above = 4, below = 4, left = 32;
            switch (b.Type)
            {
                case BlockType.Title: above += 16; break;
                case BlockType.Heading1: above += 14; break;
                case BlockType.Heading2: above += 10; break;
                case BlockType.Heading3: above += 6; break;
                case BlockType.Quote: left += 12; break;
                case BlockType.Code: above += 14; below += 50; left += 12; break; // the grey card, and the language and Copy under the code
            }
            if (b.IsList) left += 26 + Math.Clamp(b.Indent, 0, 6) * 24;
            var spacing = b.Type == BlockType.Code || b.LineSpacing <= 0 ? 1 : b.LineSpacing;
            // Segoe UI's and Consolas' own line heights, which the editor uses (PDFsharp's are a bit taller).
            var line = font.Size * (b.Type == BlockType.Code ? 1.17 : 1.33);
            return (font, above * InkScale, below * InkScale, left * InkScale, line * spacing);
        }

        private double PagedHeight(Block b)
        {
            var (font, above, below, left, line) = PagedStyle(b);
            return above + Math.Max(1, Wrap(b.Text, font, ContentW - left - PagedRight(b)).Count()) * line + below;
        }

        private static double PagedRight(Block b) => (b.Type == BlockType.Code ? 16 : 4) * InkScale;

        private void WritePagedText(Block b, int number)
        {
            var (font, above, below, left, line) = PagedStyle(b);
            // A paragraph goes to the next page whole. Only one that's longer than a page is split.
            var height = PagedHeight(b);
            if (height <= Bottom - Margin) Ensure(height);
            _y += above;
            if (b.IsList) Ensure(line);
            var marker = new XRect(Margin + left - 22 * InkScale, _y, 16 * InkScale, line);
            var brush = b.Type is BlockType.Quote or BlockType.Subtitle ? XBrushes.DimGray : b is { Type: BlockType.Checklist, Checked: true } ? XBrushes.Gray : XBrushes.Black;
            if (b.Type == BlockType.Checklist)
            {
                var size = 14 * InkScale;
                var box = new XRect(marker.X - 2 * InkScale, _y + (line - size) / 2, size, size);
                G.DrawRectangle(new XPen(XColors.DimGray, 0.7), box);
                if (b.Checked)
                {
                    var pen = new XPen(XColor.FromArgb(255, 37, 99, 235), 1.2) { LineCap = XLineCap.Round, LineJoin = XLineJoin.Round };
                    G.DrawLines(pen, new[] { new XPoint(box.X + size * 0.22, box.Y + size * 0.53), new XPoint(box.X + size * 0.44, box.Y + size * 0.78), new XPoint(box.X + size * 0.83, box.Y + size * 0.22) });
                }
            }
            else if (b.Type is BlockType.Bullet or BlockType.Numbered)
                G.DrawString(b.Type == BlockType.Bullet ? "•" : number + ".", font, brush, marker, XStringFormats.TopLeft);
            var card = new XSolidBrush(XColor.FromArgb(255, 245, 245, 245));
            foreach (var (text, start) in Wrap(b.Text, font, ContentW - left - PagedRight(b)))
            {
                _at = _at with { Char = start };
                Ensure(line);
                if (b.Type == BlockType.Code) G.DrawRectangle(card, Margin + left - 6 * InkScale, _y, ContentW - left, line);
                if (b.Type == BlockType.Quote) G.DrawLine(new XPen(XColors.LightGray, 2), Margin + 29 * InkScale, _y, Margin + 29 * InkScale, _y + line);
                G.DrawString(text, font, brush, new XRect(Margin + left, _y, ContentW - left, line), XStringFormats.TopLeft);
                _y += line;
            }
            _y += below;
        }

        /// <summary>
        /// How far into the bottom margin a drawing may go in page view. The screen and the PDF don't agree to the last
        /// line on how much text fits above it, and writing at the end of a sheet mustn't jump to the next one for that.
        /// </summary>
        private const double IntoMargin = 30;

        /// <summary>
        /// The same for a drawing that ends there, so three lines of text may differ. Its last bit of empty room, up to
        /// <see cref="EndRoom"/> (DIPs), doesn't count. That still leaves 14 points of paper below the writing.
        /// </summary>
        private const double EndIntoMargin = 40, EndRoom = 12;

        /// <summary>
        /// How much of a drawing goes on this page in page view: up to the page's end, a little more if the writing
        /// there ends just past it, or less if that would cut through writing with clear space not too far above.
        /// Heights are in points from the top of the drawing.
        /// </summary>
        private static double CutBetweenStrokes(Block b, double from, double to, double scale)
        {
            // A drawing that all but fits isn't cut at all, nor is it for the empty room at its end.
            if ((PageLayout.InkHeight(b) - EndRoom) * scale <= to + EndIntoMargin && InkBottom(b) * scale <= to + EndIntoMargin) return PageLayout.InkHeight(b) * scale;
            // A stroke that only just touches the page's end (the pen stops there in page view) stays on this page.
            const double touch = 3;
            var spans = b.Strokes.Where(s => s.Points.Count > 0)
                .Select(s => (Top: (s.Points.Min(p => p.Y) - s.Width) * scale, Bottom: (s.Points.Max(p => p.Y) - touch) * scale)).ToList();
            var past = to;
            for (var moved = true; moved;)
            {
                moved = false;
                foreach (var (top, bottom) in spans)
                    if (top < past && bottom > past) { past = bottom + touch * scale; moved = true; }
            }
            if (past <= to + IntoMargin) return past;
            var cut = to;
            for (var moved = true; moved;)
            {
                moved = false;
                foreach (var (top, bottom) in spans)
                    if (top < cut && bottom > cut) { cut = top - 0.5; moved = true; }
            }
            return cut >= to - (Bottom - Margin) * 0.3 && cut > from ? cut : to;
        }

        private void WriteBlock(Block b, int number)
        {
            if (_paged && HasPagedText(b)) { WritePagedText(b, number); return; }
            var indent = Math.Clamp(b.Indent, 0, 6) * 18.0;
            switch (b.Type)
            {
                case BlockType.Title: _y += 8; WriteWrapped(b.Text, TitleBlock, XBrushes.Black, Margin, ContentW, 1.2); _y += 4; break;
                case BlockType.Subtitle: WriteWrapped(b.Text, Subtitle, XBrushes.DimGray, Margin, ContentW, 1.3); _y += 4; break;
                case BlockType.Heading1: _y += 8; WriteWrapped(b.Text, H1, XBrushes.Black, Margin, ContentW, 1.25); _y += 4; break;
                case BlockType.Heading2: _y += 6; WriteWrapped(b.Text, H2, XBrushes.Black, Margin, ContentW, 1.25); _y += 3; break;
                case BlockType.Heading3: _y += 4; WriteWrapped(b.Text, H3, XBrushes.Black, Margin, ContentW, 1.25); _y += 2; break;
                case BlockType.Bullet:
                    WriteListItem(b.Text, "•", indent, false);
                    break;
                case BlockType.Numbered:
                    WriteListItem(b.Text, number + ".", indent, false);
                    break;
                case BlockType.Checklist:
                    {
                        Ensure(Body.Height * 1.4);
                        var x = Margin + indent;
                        var box = new XRect(x + 1, _y + 2.5, 9, 9);
                        G.DrawRectangle(new XPen(XColors.DimGray, 0.8), box);
                        if (b.Checked)
                        {
                            var pen = new XPen(XColor.FromArgb(255, 37, 99, 235), 1.4) { LineCap = XLineCap.Round, LineJoin = XLineJoin.Round };
                            G.DrawLines(pen, new[] { new XPoint(box.X + 2, box.Y + 4.8), new XPoint(box.X + 4, box.Y + 7), new XPoint(box.X + 7.5, box.Y + 2) });
                        }
                        WriteWrapped(b.Text, Body, b.Checked ? XBrushes.Gray : XBrushes.Black, x + 16, ContentW - indent - 16, 1.4);
                        break;
                    }
                case BlockType.Quote:
                    {
                        var start = _y;
                        WriteWrapped(b.Text, Italic, XBrushes.DimGray, Margin + 14, ContentW - 14, 1.4);
                        G.DrawLine(new XPen(XColors.LightGray, 2.5), Margin + 3, Math.Min(start, _y), Margin + 3, _y);
                        _y += 4;
                        break;
                    }
                case BlockType.Code:
                    {
                        var lines = b.Text.Replace("\r", "").Split('\n');
                        var lh = Mono.Height * 1.3;
                        _y += 2;
                        var lineStart = 0;
                        foreach (var line in lines)
                        {
                            _at = _at with { Char = lineStart };
                            lineStart += line.Length + 1;
                            Ensure(lh);
                            G.DrawRectangle(new XSolidBrush(XColor.FromArgb(255, 245, 245, 245)), Margin, _y, ContentW, lh);
                            G.DrawString(line, Mono, XBrushes.Black, new XRect(Margin + 6, _y + 1, ContentW - 12, lh), XStringFormats.TopLeft);
                            _y += lh;
                        }
                        _y += 6;
                        break;
                    }
                case BlockType.Divider:
                    Ensure(14);
                    G.DrawLine(new XPen(XColors.LightGray, 0.8), Margin, _y + 7, Margin + ContentW, _y + 7);
                    _y += 14;
                    break;
                case BlockType.Math:
                    WriteMath(b);
                    break;
                case BlockType.Ink:
                    WriteInk(b);
                    break;
                case BlockType.Image:
                    WriteImage(b);
                    break;
                default:
                    if (string.IsNullOrEmpty(b.Text)) { _y += Body.Height * 0.9; break; }
                    WriteWrapped(b.Text, Body, XBrushes.Black, Margin, ContentW, 1.45);
                    _y += 4;
                    break;
            }
        }

        private void WriteListItem(string text, string marker, double indent, bool _)
        {
            Ensure(Body.Height * 1.4);
            var x = Margin + indent;
            G.DrawString(marker, Body, XBrushes.Black, new XRect(x, _y, 16, Body.Height), XStringFormats.TopLeft);
            WriteWrapped(text, Body, XBrushes.Black, x + 16, ContentW - indent - 16, 1.4);
        }

        private void WriteWrapped(string text, XFont font, XBrush brush, double x, double width, double lineFactor)
        {
            var lh = font.Height * lineFactor;
            foreach (var (line, start) in Wrap(text, font, width))
            {
                _at = _at with { Char = start };
                Ensure(lh);
                G.DrawString(line, font, brush, new XRect(x, _y, width, lh), XStringFormats.TopLeft);
                _y += lh;
            }
        }

        /// <summary>The text's lines at this width, each with the index of its first character.</summary>
        private IEnumerable<(string Line, int Start)> Wrap(string text, XFont font, double width)
        {
            var paragraphs = (text ?? "").Replace("\r", "").Split('\n');
            var next = 0; // where the next word (or paragraph) starts
            foreach (var para in paragraphs)
            {
                if (para.Length == 0) { yield return ("", next); next++; continue; }
                var words = para.Split(' ');
                var line = "";
                var start = next;
                foreach (var w in words)
                {
                    var at = next;
                    next += w.Length + 1;
                    var candidate = line.Length == 0 ? w : line + " " + w;
                    if (G.MeasureString(candidate, font).Width <= width) { line = candidate; continue; }
                    if (line.Length > 0) yield return (line, start);
                    line = w;
                    start = at;
                    // Break very long words by characters.
                    while (line.Length > 1 && G.MeasureString(line, font).Width > width)
                    {
                        int n = line.Length - 1;
                        while (n > 1 && G.MeasureString(line[..n], font).Width > width) n--;
                        yield return (line[..n], start);
                        line = line[n..];
                        start += n;
                    }
                }
                yield return (line, start);
            }
        }

        /// <summary>How far down a drawing area its writing goes (DIPs).</summary>
        private static double InkBottom(Block b) =>
            b.Strokes.Where(s => s.Points.Count > 0).Select(s => s.Points.Max(p => p.Y) + s.Width).DefaultIfEmpty(0).Max();

        private void WriteInk(Block b)
        {
            var bgH = PdfPageSize.Width(b) * _source.Aspect(b);
            var blockH = Math.Max(PageLayout.InkHeight(b), bgH);
            var (left, scale) = (Margin, InkScale);
            if (bgH > 0)
            {
                // An imported PDF page stays on one page: shrink it a little if it's taller than this one (A4 is), along
                // with any ink just below it. Cut in two, its text would be there twice.
                var whole = blockH <= bgH * 1.15 ? blockH : bgH;
                scale = Math.Min(InkScale, (Bottom - Margin) / whole);
                left = Margin + (ContentW - PageLayout.ContentWidth * scale) / 2;
                if (scale < InkScale) _shrunk[b] = (left, scale);
                if (_y + whole * scale > Bottom + 0.5) NewPage();
            }
            var totalPt = blockH * scale;

            // Move to a fresh page if it fits there but not here.
            if (bgH <= 0 && !_paged && _y + totalPt > Bottom && totalPt <= Bottom - Margin) NewPage();

            // Page view: a drawing area that starts at the very end of a page would move to the next one whole. If its
            // writing still fits (into the margin a little, as on screen, where the text above can come out a line
            // shorter), it stays, without the empty room under the writing.
            var inkBottom = InkBottom(b) * scale;
            var stay = _paged && bgH <= 0 && _y >= Bottom - 20 && _y > Margin + 1 && _y + inkBottom <= Bottom + EndIntoMargin;
            if (stay) totalPt = Math.Max(0, Math.Min(totalPt, Math.Max(inkBottom, Bottom - _y)));

            double offsetPt = 0;
            while (offsetPt < totalPt - 0.5)
            {
                _at = _at with { InkY = offsetPt / scale };
                if (stay) { DrawInkSlice(b, bgH, left, scale, offsetPt, totalPt - offsetPt); _y += totalPt - offsetPt; break; }
                if (_y >= Bottom - 20) NewPage();
                var slice = Math.Min(totalPt - offsetPt, Bottom - _y);
                var cut = false;
                if (_paged && bgH <= 0 && slice < totalPt - offsetPt - 0.5)
                {
                    slice = Math.Min(totalPt, CutBetweenStrokes(b, offsetPt, offsetPt + slice, scale)) - offsetPt;
                    cut = slice < totalPt - offsetPt - 0.5;
                }
                DrawInkSlice(b, bgH, left, scale, offsetPt, slice);
                offsetPt += slice;
                _y += slice;
                if (cut)
                {
                    _at = _at with { InkY = offsetPt / scale };
                    NewPage();
                }
            }
            _y += 6;
        }

        /// <summary>Draws the part of a drawing area from <paramref name="offsetPt"/> down, <paramref name="slice"/> tall, at the current line.</summary>
        private void DrawInkSlice(Block b, double bgH, double left, double scale, double offsetPt, double slice)
        {
            var state = G.Save();
            G.IntersectClip(new XRect(left, _y, PageLayout.ContentWidth * scale, slice));
            G.TranslateTransform(left, _y - offsetPt);
            G.ScaleTransform(scale);
            if (!_layoutOnly && bgH > 0 && offsetPt < bgH * scale - 0.5) _source.Draw(G, b, new XRect(PdfPageSize.Left(b), 0, PdfPageSize.Width(b), bgH));
            if (!_layoutOnly) foreach (var s in b.Strokes) DrawStroke(G, s);
            G.Restore(state);
        }

        private void WriteMath(Block b)
        {
            Equations.MathImage? math = null;
            try { math = Equations.MathRenderer.Render(b.Text, 16, 0xFF000000, 4); }
            catch { /* fall back to the LaTeX source below */ }
            if (math is null || math.Png.Length == 0)
            {
                if (!string.IsNullOrWhiteSpace(b.Text)) WriteWrapped(b.Text, Mono, XBrushes.Black, Margin, ContentW, 1.3);
                return;
            }
            using var stream = new MemoryStream(math.Png);
            using var img = XImage.FromStream(stream);
            var w = math.Width * InkScale;
            var h = math.Height * InkScale;
            if (w > ContentW) { h *= ContentW / w; w = ContentW; }
            _y += 4;
            Ensure(h);
            G.DrawImage(img, Margin + (ContentW - w) / 2, _y, w, h);
            _y += h + 6;
        }

        private void WriteImage(Block b)
        {
            if (b.ImagePath is null) return;
            var path = _library.ResolveAttachment(b.ImagePath);
            if (!File.Exists(path)) return;
            using var img = XImage.FromFile(path);
            var w = Math.Min(ContentW, b.ImageWidth > 0 ? b.ImageWidth * InkScale : img.PointWidth);
            var h = w * img.PixelHeight / Math.Max(1, img.PixelWidth);
            if (h > Bottom - Margin) { h = Bottom - Margin; w = h * img.PixelWidth / Math.Max(1, img.PixelHeight); }
            Ensure(h);
            G.DrawImage(img, Margin, _y, w, h);
            _y += h + 8;
        }

        public static void DrawStroke(XGraphics g, Stroke s)
        {
            if (s.Points.Count == 0) return;
            var (a, r, gr, bl) = InkColors.Split(s.Color);
            var color = XColor.FromArgb((int)(a * s.Opacity), r, gr, bl);
            if (s.Fill != 0 && s.IsClosedShape)
            {
                var (fa, fr, fg, fb) = InkColors.Split(s.Fill);
                g.DrawPolygon(new XSolidBrush(XColor.FromArgb(fa, fr, fg, fb)), s.Points.Select(p => new XPoint(p.X, p.Y)).ToArray(), XFillMode.Winding);
            }
            if (s.Points.Count == 1)
            {
                var p = s.Points[0];
                var d = s.WidthAt(p);
                g.DrawEllipse(new XSolidBrush(color), p.X - d / 2, p.Y - d / 2, d, d);
                return;
            }
            if (s.Uniform || s.Tool == StrokeTool.Highlighter)
            {
                var pen = new XPen(color, s.Width) { LineCap = XLineCap.Round, LineJoin = XLineJoin.Round };
                g.DrawLines(pen, s.Points.Select(p => new XPoint(p.X, p.Y)).ToArray());
                return;
            }
            for (int i = 1; i < s.Points.Count; i++)
            {
                var p0 = s.Points[i - 1];
                var p1 = s.Points[i];
                var pen = new XPen(color, s.WidthAt(p1)) { LineCap = XLineCap.Round };
                g.DrawLine(pen, p0.X, p0.Y, p1.X, p1.Y);
            }
        }
    }
}

/// <summary>Finds a sans and a mono font on the machine (Segoe UI / Consolas on Windows, DejaVu etc. elsewhere).</summary>
public sealed class QuillFontResolver : IFontResolver
{
    public const string Sans = "Quill Sans";
    public const string Mono = "Quill Mono";

    private static readonly object Gate = new();
    private static bool _registered;

    public static void EnsureRegistered()
    {
        lock (Gate)
        {
            if (_registered) return;
            if (GlobalFontSettings.FontResolver is null) GlobalFontSettings.FontResolver = new QuillFontResolver();
            _registered = true;
        }
    }

    private static readonly string[] Dirs =
    {
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Fonts"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "Windows", "Fonts"),
        "/usr/share/fonts", "/usr/local/share/fonts", "/Library/Fonts", "/System/Library/Fonts",
    };

    private static readonly Dictionary<string, string[]> Candidates = new()
    {
        ["sans"] = new[] { "segoeui.ttf", "arial.ttf", "DejaVuSans.ttf", "LiberationSans-Regular.ttf", "FreeSans.ttf" },
        ["sans-b"] = new[] { "segoeuib.ttf", "arialbd.ttf", "DejaVuSans-Bold.ttf", "LiberationSans-Bold.ttf", "FreeSansBold.ttf" },
        ["sans-i"] = new[] { "segoeuii.ttf", "ariali.ttf", "DejaVuSans-Oblique.ttf", "LiberationSans-Italic.ttf", "FreeSansOblique.ttf" },
        ["sans-bi"] = new[] { "segoeuiz.ttf", "arialbi.ttf", "DejaVuSans-BoldOblique.ttf", "LiberationSans-BoldItalic.ttf", "FreeSansBoldOblique.ttf" },
        ["mono"] = new[] { "consola.ttf", "cour.ttf", "DejaVuSansMono.ttf", "LiberationMono-Regular.ttf", "FreeMono.ttf" },
    };

    private readonly Dictionary<string, byte[]?> _cache = new();

    public FontResolverInfo? ResolveTypeface(string familyName, bool bold, bool italic)
    {
        if (familyName.Equals(Mono, StringComparison.OrdinalIgnoreCase) || familyName.Contains("mono", StringComparison.OrdinalIgnoreCase))
            return new FontResolverInfo("mono", bold, italic);
        var key = (bold, italic) switch { (true, true) => "sans-bi", (true, false) => "sans-b", (false, true) => "sans-i", _ => "sans" };
        // Fall back to simulated styles if the styled file is missing.
        if (Find(key) is null) return new FontResolverInfo("sans", bold, italic);
        return new FontResolverInfo(key);
    }

    public byte[]? GetFont(string faceName)
    {
        lock (_cache)
        {
            if (_cache.TryGetValue(faceName, out var cached)) return cached;
            var path = Find(faceName) ?? Find("sans");
            var data = path is null ? null : File.ReadAllBytes(path);
            _cache[faceName] = data;
            return data;
        }
    }

    private static string? Find(string key)
    {
        foreach (var name in Candidates[key])
            foreach (var dir in Dirs)
            {
                if (!Directory.Exists(dir)) continue;
                var direct = Path.Combine(dir, name);
                if (File.Exists(direct)) return direct;
                try
                {
                    var hit = Directory.EnumerateFiles(dir, name, SearchOption.AllDirectories).FirstOrDefault();
                    if (hit is not null) return hit;
                }
                catch (UnauthorizedAccessException) { }
                catch (IOException) { }
            }
        return null;
    }
}
