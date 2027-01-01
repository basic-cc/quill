using Quill.Core.Text;

namespace Quill.Core.Model;

/// <summary>Top level container, e.g. "School" or "Work".</summary>
public sealed class Notebook
{
    public string Id { get; set; } = NewId();
    public string Title { get; set; } = "Untitled notebook";
    public uint Color { get; set; } = 0xFF3B6FD8;
    public int SortOrder { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public static string NewId() => Guid.NewGuid().ToString("N");
}

public sealed class Section
{
    public string Id { get; set; } = Notebook.NewId();
    public string NotebookId { get; set; } = "";
    public string Title { get; set; } = "Untitled section";
    public int SortOrder { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class Page
{
    public string Id { get; set; } = Notebook.NewId();
    public string SectionId { get; set; } = "";
    public string Title { get; set; } = "";
    public int SortOrder { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>Free ink written over typed text ("write over text" mode). Page coordinates, in DIPs.</summary>
    public List<Stroke> Annotations { get; set; } = new();

    public List<Block> Blocks { get; set; } = new();

    /// <summary>
    /// Where this page shows its title and date, chosen in its … menu in the sidebar: true in the window's top left
    /// corner, false on the page. Null follows the default in Settings.
    /// </summary>
    public bool? HeaderInCorner { get; set; }

    /// <summary>
    /// Page layout chosen for this page from its … menu: true shows it on sheets of paper with page breaks, false
    /// pageless (one continuous canvas). Null follows the default in Settings.
    /// </summary>
    public bool? Paged { get; set; }

    /// <summary>
    /// PNG picture of the top of the page, stored in the file for File Explorer thumbnails. Written on save
    /// (see <see cref="Export.PagePreview"/>); null when the file has none.
    /// </summary>
    public byte[]? Preview { get; set; }

    public string DisplayTitle => string.IsNullOrWhiteSpace(Title) ? "Untitled page" : Title;

    /// <summary>A copy with the same ids that shares nothing editable with this page, to save while this one is edited.</summary>
    public Page Snapshot()
    {
        var p = (Page)MemberwiseClone();
        p.Annotations = Annotations.Select(s => s.Clone()).ToList();
        p.Blocks = Blocks.Select(b => b.Clone(newId: false)).ToList();
        return p;
    }
}

public enum BlockType
{
    Paragraph = 0,
    Heading1 = 1,
    Heading2 = 2,
    Heading3 = 3,
    Bullet = 4,
    Numbered = 5,
    Checklist = 6,
    Quote = 7,
    Code = 8,
    Divider = 9,
    /// <summary>A display equation. <see cref="Block.Text"/> holds the LaTeX source.</summary>
    Math = 10,
    /// <summary>A large title line inside the page (the "Title" paragraph style).</summary>
    Title = 11,
    /// <summary>A muted line under a title (the "Subtitle" paragraph style).</summary>
    Subtitle = 12,
    Ink = 20,
    Image = 21,
}

public sealed class Block
{
    public string Id { get; set; } = Notebook.NewId();
    public string PageId { get; set; } = "";
    public BlockType Type { get; set; }
    public int SortOrder { get; set; }

    /// <summary>Text content for text blocks. For ink blocks: text recognised from the handwriting (used by search).</summary>
    public string Text { get; set; } = "";

    public bool Checked { get; set; }

    /// <summary>Code blocks: the language id used for Markdown fences (e.g. "python"), or null for plain text.</summary>
    public string? Language { get; set; }

    /// <summary>List indent level (0..6).</summary>
    public int Indent { get; set; }

    /// <summary>Inline formatting runs over <see cref="Text"/> (bold, italic, colour, links...). Empty for plain text.</summary>
    public List<TextSpan> Spans { get; set; } = new();

    public TextAlign Align { get; set; }

    /// <summary>Line spacing as a multiple of single spacing (1, 1.15, 1.5, 2).</summary>
    public double LineSpacing { get; set; } = 1;

    // Ink / image blocks
    public double Height { get; set; } = 240;
    public List<Stroke> Strokes { get; set; } = new();

    /// <summary>Relative path (inside the attachments folder) of an image. For ink blocks this is a background (e.g. an imported PDF page).</summary>
    public string? ImagePath { get; set; }
    public double ImageWidth { get; set; }
    public double ImageHeight { get; set; }

    /// <summary>
    /// For an imported PDF page: the original PDF (relative path in the attachments folder), which page of it this is
    /// (0-based), and the file's name when it was imported. Every import keeps its own copy, so the path also tells
    /// which pages came in together (see <see cref="Import.PdfGroups"/>). Null for pages imported before this was kept.
    /// </summary>
    public string? PdfPath { get; set; }
    public int PdfPage { get; set; }
    public string? PdfName { get; set; }

    /// <summary>
    /// A blank page added below an imported one, for more notes. It belongs with that PDF and has the size of its page
    /// <see cref="PdfPage"/>, but none of its content.
    /// </summary>
    public bool PdfBlank { get; set; }

    /// <summary>
    /// How wide the PDF page behind a drawing area is shown, in DIPs. 0 until it's resized. See <see cref="Ink.PdfPageSize"/>.
    /// </summary>
    public double DisplayWidth { get; set; }

    /// <summary>
    /// Where the editor last laid this block out: its slot's top (column coordinates, margins included) and height,
    /// in DIPs. Recorded for pages with "write over text" ink so exports can put that ink back over the right block
    /// (see <see cref="Export.OverTextInk"/>). Null when unknown, e.g. a page not opened since this was added.
    /// </summary>
    public EditorSlot? Layout { get; set; }

    /// <summary>
    /// The writing area over this block was stretched by hand to take in the next block too, so the two count as one
    /// area (one outline, dragged together) even where no writing crosses between them. See <see cref="Ink.TextInkAnchors"/>.
    /// </summary>
    public bool JoinNext { get; set; }

    public bool IsText => Type < BlockType.Ink && Type != BlockType.Divider;
    public bool IsList => Type is BlockType.Bullet or BlockType.Numbered or BlockType.Checklist;

    /// <summary>Text blocks that take inline formatting (everything but code and LaTeX).</summary>
    public bool IsRich => IsText && Type is not (BlockType.Code or BlockType.Math);

    public Block Clone(bool newId = true)
    {
        var b = (Block)MemberwiseClone();
        if (newId) b.Id = Notebook.NewId();
        b.Strokes = Strokes.Select(s => s.Clone()).ToList();
        b.Spans = new List<TextSpan>(Spans);
        return b;
    }
}

public enum StrokeTool
{
    Pen = 0,
    Pencil = 1,
    Fountain = 2,
    Highlighter = 3,
}

/// <summary>A block's place in the editor's page column, in DIPs.</summary>
public readonly record struct EditorSlot(double Top, double Height)
{
    public double Bottom => Top + Height;
}

public readonly record struct StrokePoint(float X, float Y, float Pressure = 0.5f);

public sealed class Stroke
{
    public uint Color { get; set; } = 0xFF000000;
    /// <summary>Nominal width in DIPs at pressure 0.5.</summary>
    public float Width { get; set; } = 2.5f;
    public StrokeTool Tool { get; set; } = StrokeTool.Pen;
    /// <summary>When true the width ignores pressure (shapes, straight lines, highlighter).</summary>
    public bool Uniform { get; set; }
    public List<StrokePoint> Points { get; set; } = new();

    /// <summary>Fill colour (ARGB) for closed shapes; 0 means no fill.</summary>
    public uint Fill { get; set; }

    /// <summary>A closed outline (rectangle, ellipse, triangle) that can be filled.</summary>
    public bool IsClosedShape =>
        Points.Count >= 4 && Math.Abs(Points[0].X - Points[^1].X) < 0.5f && Math.Abs(Points[0].Y - Points[^1].Y) < 0.5f;

    public Stroke Clone() => new()
    {
        Fill = Fill,
        Color = Color,
        Width = Width,
        Tool = Tool,
        Uniform = Uniform,
        Points = new List<StrokePoint>(Points),
    };

    /// <summary>Width actually used to draw a segment ending at point <paramref name="p"/>.</summary>
    public float WidthAt(StrokePoint p)
    {
        if (Uniform || Tool == StrokeTool.Highlighter) return Width;
        var pressure = Math.Clamp(p.Pressure, 0.05f, 1f);
        return Tool switch
        {
            StrokeTool.Fountain => Width * (0.25f + 1.75f * pressure),
            StrokeTool.Pencil => Width * (0.5f + 0.7f * pressure),
            _ => Width * (0.6f + 0.8f * pressure),
        };
    }

    /// <summary>Opacity used when drawing the stroke.</summary>
    public float Opacity => Tool switch
    {
        StrokeTool.Highlighter => 0.38f,
        StrokeTool.Pencil => 0.8f,
        _ => 1f,
    };
}

public sealed record SearchResult(string PageId, string PageTitle, string SectionTitle, string NotebookTitle, string Snippet);
