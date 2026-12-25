using System.IO.Compression;
using System.Text;
using Quill.Core.Ink;
using Quill.Core.Model;
using Quill.Core.Text;

namespace Quill.Core.Export;

/// <summary>How a Markdown export carries its drawings and pictures.</summary>
public enum MarkdownImageMode
{
    /// <summary>Image files in an "images" folder next to the .md, linked relatively.</summary>
    Folder,
    /// <summary>Everything inside the .md as base64 data URIs, so the one file is self-contained.</summary>
    Embedded,
}

public sealed class MarkdownExportOptions
{
    public MarkdownImageMode Images { get; init; } = MarkdownImageMode.Folder;

    /// <summary>
    /// Renders a drawing area (its ink plus any PDF page behind it) to PNG bytes, in the ink's stored "paper"
    /// colours. The app passes its Win2D renderer; without one (or when it returns null) ink falls back to SVG.
    /// </summary>
    public Func<Block, byte[]?>? RenderInkPng { get; init; }

    public static MarkdownExportOptions Default { get; } = new();
}

/// <summary>
/// Exports pages to Markdown. Drawing areas become PNGs (or SVGs without a renderer) in an "images" folder next
/// to the .md file, or are embedded as data URIs; images are handled the same way. Handwriting that was
/// converted/recognised is kept as an HTML comment.
/// </summary>
public sealed class MarkdownExporter
{
    /// <summary>Name of the folder next to each .md file that holds its pictures.</summary>
    public const string ImagesFolder = "images";

    private readonly Library _library;
    private readonly MarkdownExportOptions _options;

    public MarkdownExporter(Library library, MarkdownExportOptions? options = null)
    {
        _library = library;
        _options = options ?? MarkdownExportOptions.Default;
    }

    private bool Embed => _options.Images == MarkdownImageMode.Embedded;

    /// <summary>
    /// True if the page has "write over text" ink. Markdown can't draw over its own text (it reflows in every viewer),
    /// so that ink is saved as pictures of its own below the text; the app says so before exporting such pages.
    /// </summary>
    public static bool HasInkOverText(Page page) => page.Annotations.Any(a => a.Points.Count > 0);

    /// <summary>True if any page of the section <see cref="HasInkOverText(Page)"/>.</summary>
    public bool HasInkOverText(Section section) =>
        _library.Store.GetPages(section.Id).Any(p => _library.Store.LoadPage(p.Id) is { } page && HasInkOverText(page));

    /// <summary>True if any page of the notebook <see cref="HasInkOverText(Page)"/>.</summary>
    public bool HasInkOverText(Notebook notebook) => _library.Store.GetSections(notebook.Id).Any(HasInkOverText);

    /// <summary>Converts a page to Markdown. Assets are written to <paramref name="assetsDir"/>, referenced via <paramref name="assetsRelative"/>.</summary>
    public string ToMarkdown(Page page, string? assetsDir = null, string assetsRelative = ImagesFolder)
    {
        var sb = new StringBuilder();
        sb.Append("# ").AppendLine(page.DisplayTitle).AppendLine();
        int number = 0;
        int inkIndex = 0;
        var slug = Slug(page.DisplayTitle);
        BlockType? previous = null;
        var overText = InkOverText(page);
        int overTextIndex = 0;
        WriteInkOverText(-1);

        for (int i = 0; i < page.Blocks.Count; i++)
        {
            var b = page.Blocks[i];
            // Lists stay tight; everything else is separated by a blank line.
            bool tightList = b.IsList && previous is not null && previous == b.Type;
            if (!tightList && sb.Length > 0 && !EndsWithBlankLine(sb)) sb.AppendLine();
            if (b.Type != BlockType.Numbered) number = 0;
            var indent = new string(' ', Math.Clamp(b.Indent, 0, 6) * 2);

            switch (b.Type)
            {
                case BlockType.Title: sb.Append("# ").AppendLine(OneLine(Inline(b))); break;
                case BlockType.Heading1: sb.Append("## ").AppendLine(OneLine(Inline(b))); break;
                case BlockType.Heading2: sb.Append("### ").AppendLine(OneLine(Inline(b))); break;
                case BlockType.Heading3: sb.Append("#### ").AppendLine(OneLine(Inline(b))); break;
                case BlockType.Bullet: sb.Append(indent).Append("- ").AppendLine(OneLine(Inline(b))); break;
                case BlockType.Numbered: sb.Append(indent).Append(++number).Append(". ").AppendLine(OneLine(Inline(b))); break;
                case BlockType.Checklist: sb.Append(indent).Append(b.Checked ? "- [x] " : "- [ ] ").AppendLine(OneLine(Inline(b))); break;
                case BlockType.Quote:
                    foreach (var line in Inline(b).Replace("\r", "").Split('\n')) sb.Append("> ").AppendLine(line);
                    break;
                case BlockType.Code:
                    sb.Append("```").AppendLine(b.Language ?? "").AppendLine(b.Text.Replace("\r", "")).AppendLine("```");
                    break;
                case BlockType.Divider: sb.AppendLine("---"); break;
                case BlockType.Math:
                    sb.AppendLine("$$").AppendLine(b.Text.Replace("\r", "").Trim()).AppendLine("$$");
                    break;
                case BlockType.Ink:
                    inkIndex++;
                    WriteInk(sb, b, $"{slug}-drawing-{inkIndex}", assetsDir, assetsRelative);
                    break;
                case BlockType.Image:
                    if (b.ImagePath is not null && Picture(b.ImagePath, assetsDir, assetsRelative) is { } link)
                        sb.Append("![").Append(OneLine(b.Text)).Append("](").Append(link).AppendLine(")");
                    break;
                default: // paragraphs and subtitles
                    sb.AppendLine(Inline(b).Replace("\r", "").Replace("\n", "  \n"));
                    break;
            }
            previous = b.Type;
            WriteInkOverText(i);
        }
        return sb.ToString().TrimEnd() + "\n";

        // The picture of the ink written over the text that ends with this block (-1: over the title).
        void WriteInkOverText(int block)
        {
            if (!overText.TryGetValue(block, out var ink)) return;
            if (!EndsWithBlankLine(sb)) sb.AppendLine();
            WriteInk(sb, ink, $"{slug}-over-text-{++overTextIndex}", assetsDir, assetsRelative, "drawing over text");
            previous = null;
        }
    }

    /// <summary>
    /// The page's "write over text" ink as drawing areas of its own, by the index of the block each goes below (-1 for
    /// ink over the title). Ink that joins several blocks stays one picture, below the last of them. On a page whose
    /// layout was never saved there's no telling which text the ink is on, so it all goes in one picture at the end.
    /// </summary>
    private static Dictionary<int, Block> InkOverText(Page page)
    {
        var ink = page.Annotations.Where(s => s.Points.Count > 0).ToList();
        if (ink.Count == 0) return new();
        if (page.Blocks.Any(b => b.Layout is null))
            return new() { [page.Blocks.Count - 1] = Drawing(ink) };

        var slots = page.Blocks.Select(b => new AnchorSlot(b.Id, b.Layout!.Value, b.Type != BlockType.Ink)).ToList();
        var plain = slots.Select(s => s.Slot).ToList();
        var anchors = new TextInkAnchors();
        anchors.Reset(slots);
        var groups = anchors.Groups(ink, slots, page.Blocks.Select(b => b.JoinNext).ToList());
        return ink.GroupBy(s =>
        {
            var block = TextInkAnchors.Locate(s, plain);
            return block < 0 || groups[block] < 0 ? block : Array.LastIndexOf(groups, groups[block]);
        }).ToDictionary(g => g.Key, g => Drawing(g));
    }

    /// <summary>A drawing area holding copies of the strokes, moved to its top left corner.</summary>
    private static Block Drawing(IEnumerable<Stroke> strokes)
    {
        const float margin = 16;
        var copies = strokes.Select(s => s.Clone()).ToList();
        var bounds = InkGeometry.Bounds(copies);
        foreach (var s in copies) InkGeometry.Translate(s, margin - bounds.X, margin - bounds.Y);
        return new Block { Type = BlockType.Ink, Strokes = copies, Height = bounds.Height + 2 * margin };
    }

    /// <summary>Writes one page to "&lt;dir&gt;/&lt;title&gt;.md" (+ assets). Returns the file path.</summary>
    public string ExportPage(Page page, string directory)
    {
        Directory.CreateDirectory(directory);
        var file = UniquePath(directory, SafeFileName(page.DisplayTitle), ".md");
        File.WriteAllText(file, ToMarkdown(page, Embed ? null : Path.Combine(directory, ImagesFolder)));
        return file;
    }

    /// <summary>Writes every page of a section into "&lt;dir&gt;/&lt;section&gt;/".</summary>
    public string ExportSection(Section section, string directory)
    {
        var dir = Path.Combine(directory, SafeFileName(section.Title));
        foreach (var header in _library.Store.GetPages(section.Id))
        {
            var page = _library.Store.LoadPage(header.Id);
            if (page is not null) ExportPage(page, dir);
        }
        Directory.CreateDirectory(dir);
        return dir;
    }

    /// <summary>Writes a notebook as "&lt;dir&gt;/&lt;notebook&gt;/&lt;section&gt;/&lt;page&gt;.md".</summary>
    public string ExportNotebook(Notebook notebook, string directory)
    {
        var dir = Path.Combine(directory, SafeFileName(notebook.Title));
        Directory.CreateDirectory(dir);
        foreach (var s in _library.Store.GetSections(notebook.Id)) ExportSection(s, dir);
        return dir;
    }

    /// <summary>
    /// Packs an export into one .zip in <paramref name="directory"/> so the .md files and their images folders
    /// travel together. <paramref name="export"/> writes into the folder it is given. Returns the zip's path.
    /// </summary>
    public static string ExportZip(string directory, string name, Action<string> export)
    {
        var temp = Path.Combine(Path.GetTempPath(), "quill-md-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(temp);
            export(temp);
            Directory.CreateDirectory(directory);
            var zip = UniquePath(directory, SafeFileName(name), ".zip");
            ZipFile.CreateFromDirectory(temp, zip, CompressionLevel.Optimal, includeBaseDirectory: false);
            return zip;
        }
        finally
        {
            try { Directory.Delete(temp, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>
    /// One drawing area: a single PNG of the ink over any PDF page behind it when a renderer is available,
    /// otherwise the page picture plus an SVG of the ink, as before.
    /// </summary>
    private void WriteInk(StringBuilder sb, Block b, string baseName, string? assetsDir, string assetsRelative, string? alt = null)
    {
        var bgExists = b.ImagePath is not null && File.Exists(_library.ResolveAttachment(b.ImagePath));
        var hasContent = b.Strokes.Count > 0 || bgExists;
        var canWrite = Embed || assetsDir is not null;

        byte[]? png = hasContent && canWrite ? _options.RenderInkPng?.Invoke(b) : null;
        if (png is not null)
        {
            sb.Append("![").Append(alt ?? "drawing").Append("](").Append(Write(png, baseName + ".png", "image/png", assetsDir, assetsRelative)).AppendLine(")");
        }
        else if (canWrite)
        {
            if (b.ImagePath is not null && Picture(b.ImagePath, assetsDir, assetsRelative) is { } bg)
                sb.Append("![page](").Append(bg).AppendLine(")");
            if (b.Strokes.Count > 0)
            {
                var svg = Encoding.UTF8.GetBytes(SvgInk.Render(b.Strokes, Math.Max(PageLayout.ContentWidth, InkGeometry.Bounds(b.Strokes).Right + 8), PageLayout.InkHeight(b)));
                sb.Append("![").Append(alt ?? "handwriting").Append("](").Append(Write(svg, baseName + ".svg", "image/svg+xml", assetsDir, assetsRelative)).AppendLine(")");
            }
        }
        if (!string.IsNullOrWhiteSpace(b.Text))
            sb.Append("<!-- handwriting: ").Append(OneLine(b.Text).Replace("--", "—")).AppendLine(" -->");
    }

    /// <summary>Link for an attached picture: copied into the images folder, or embedded. Null if it's missing.</summary>
    private string? Picture(string relative, string? assetsDir, string assetsRelative)
    {
        var src = _library.ResolveAttachment(relative);
        if (!File.Exists(src)) return null;
        var name = Path.GetFileName(relative);
        if (Embed) return DataUri(File.ReadAllBytes(src), MimeType(name));
        if (assetsDir is null) return null;
        Directory.CreateDirectory(assetsDir);
        var dest = Path.Combine(assetsDir, name);
        if (!File.Exists(dest)) File.Copy(src, dest);
        return assetsRelative + "/" + Uri.EscapeDataString(name);
    }

    /// <summary>Writes generated bytes as "&lt;assetsDir&gt;/&lt;name&gt;" and returns its link, or a data URI when embedding.</summary>
    private string Write(byte[] bytes, string name, string mime, string? assetsDir, string assetsRelative)
    {
        if (Embed || assetsDir is null) return DataUri(bytes, mime);
        Directory.CreateDirectory(assetsDir);
        File.WriteAllBytes(Path.Combine(assetsDir, name), bytes);
        return assetsRelative + "/" + Uri.EscapeDataString(name);
    }

    public static string DataUri(byte[] bytes, string mime) => $"data:{mime};base64,{Convert.ToBase64String(bytes)}";

    public static string MimeType(string fileName) => Path.GetExtension(fileName).ToLowerInvariant() switch
    {
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".gif" => "image/gif",
        ".bmp" => "image/bmp",
        ".webp" => "image/webp",
        ".svg" => "image/svg+xml",
        _ => "application/octet-stream",
    };

    private static bool EndsWithBlankLine(StringBuilder sb) =>
        sb.Length >= 2 && sb[^1] == '\n' && (sb[^2] == '\n' || (sb.Length >= 3 && sb[^2] == '\r' && sb[^3] == '\n'));

    /// <summary>Block text with bold, italic, strikethrough and links as Markdown.</summary>
    private static string Inline(Block b) => RichText.ToMarkdown(b.Text, b.Spans);

    private static string OneLine(string s) => s.Replace("\r", "").Replace('\n', ' ').Trim();

    public static string SafeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars().Concat(new[] { '<', '>', ':', '"', '/', '\\', '|', '?', '*' }).ToHashSet();
        var clean = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim().TrimEnd('.');
        if (clean.Length == 0) clean = "Untitled";
        return clean.Length > 80 ? clean[..80] : clean;
    }

    public static string Slug(string name)
    {
        var s = new string(name.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray());
        while (s.Contains("--")) s = s.Replace("--", "-");
        s = s.Trim('-');
        return s.Length == 0 ? "page" : (s.Length > 40 ? s[..40] : s);
    }

    public static string UniquePath(string dir, string baseName, string ext)
    {
        var path = Path.Combine(dir, baseName + ext);
        for (int i = 2; File.Exists(path); i++) path = Path.Combine(dir, $"{baseName} ({i}){ext}");
        return path;
    }
}
