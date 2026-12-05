using System.Text;
using Quill.Core.Model;
using Quill.Core.Text;

namespace Quill.Core.Export;

/// <summary>
/// Exports pages to Markdown. Ink blocks become SVG files in an "assets" folder next to the .md file,
/// images are copied there too. Handwriting that was converted/recognised is kept as an HTML comment.
/// </summary>
public sealed class MarkdownExporter
{
    private readonly Library _library;

    public MarkdownExporter(Library library) => _library = library;

    /// <summary>Converts a page to Markdown. Assets are written to <paramref name="assetsDir"/>, referenced via <paramref name="assetsRelative"/>.</summary>
    public string ToMarkdown(Page page, string? assetsDir = null, string assetsRelative = "assets")
    {
        var sb = new StringBuilder();
        sb.Append("# ").AppendLine(page.DisplayTitle).AppendLine();
        int number = 0;
        int inkIndex = 0;
        var slug = Slug(page.DisplayTitle);
        BlockType? previous = null;

        foreach (var b in page.Blocks)
        {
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
                    {
                        inkIndex++;
                        if (b.ImagePath is not null && assetsDir is not null)
                        {
                            var bg = CopyAsset(b.ImagePath, assetsDir);
                            if (bg is not null) sb.Append("![page](").Append(assetsRelative).Append('/').Append(bg).AppendLine(")");
                        }
                        if (b.Strokes.Count > 0 && assetsDir is not null)
                        {
                            Directory.CreateDirectory(assetsDir);
                            var name = $"{slug}-ink-{inkIndex}.svg";
                            File.WriteAllText(Path.Combine(assetsDir, name),
                                SvgInk.Render(b.Strokes, PageLayout.ContentWidth, PageLayout.InkHeight(b)));
                            sb.Append("![handwriting](").Append(assetsRelative).Append('/').Append(name).AppendLine(")");
                        }
                        if (!string.IsNullOrWhiteSpace(b.Text))
                            sb.Append("<!-- handwriting: ").Append(OneLine(b.Text).Replace("--", "—")).AppendLine(" -->");
                        break;
                    }
                case BlockType.Image:
                    if (b.ImagePath is not null && assetsDir is not null)
                    {
                        var name = CopyAsset(b.ImagePath, assetsDir);
                        if (name is not null) sb.Append("![").Append(OneLine(b.Text)).Append("](").Append(assetsRelative).Append('/').Append(name).AppendLine(")");
                    }
                    break;
                default: // paragraphs and subtitles
                    sb.AppendLine(Inline(b).Replace("\r", "").Replace("\n", "  \n"));
                    break;
            }
            previous = b.Type;
        }
        return sb.ToString().TrimEnd() + "\n";
    }

    /// <summary>Writes one page to "&lt;dir&gt;/&lt;title&gt;.md" (+ assets). Returns the file path.</summary>
    public string ExportPage(Page page, string directory)
    {
        Directory.CreateDirectory(directory);
        var file = UniquePath(directory, SafeFileName(page.DisplayTitle), ".md");
        File.WriteAllText(file, ToMarkdown(page, Path.Combine(directory, "assets")));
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

    private string? CopyAsset(string relative, string assetsDir)
    {
        var src = _library.ResolveAttachment(relative);
        if (!File.Exists(src)) return null;
        Directory.CreateDirectory(assetsDir);
        var name = Path.GetFileName(relative);
        var dest = Path.Combine(assetsDir, name);
        if (!File.Exists(dest)) File.Copy(src, dest);
        return name;
    }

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
