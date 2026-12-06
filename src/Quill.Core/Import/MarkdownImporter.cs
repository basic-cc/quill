using System.Text;
using System.Text.RegularExpressions;
using Quill.Core.Model;
using Quill.Core.Text;

namespace Quill.Core.Import;

/// <summary>
/// Imports Markdown (.md / .markdown / .txt) into pages. Supports headings, paragraphs, bullet/numbered/check lists,
/// quotes, fenced code, dividers, local images (copied into the attachments folder), and inline bold, italic,
/// strikethrough and links.
/// </summary>
public sealed partial class MarkdownImporter
{
    private readonly Library _library;

    public MarkdownImporter(Library library) => _library = library;

    [GeneratedRegex(@"^(\s*)[-*+]\s+\[( |x|X)\]\s?(.*)$")] private static partial Regex CheckRx();
    [GeneratedRegex(@"^(\s*)[-*+]\s+(.*)$")] private static partial Regex BulletRx();
    [GeneratedRegex(@"^(\s*)\d+[.)]\s+(.*)$")] private static partial Regex NumberRx();
    [GeneratedRegex(@"^(#{1,6})\s+(.*?)\s*#*\s*$")] private static partial Regex HeadingRx();
    [GeneratedRegex(@"^\s*!\[([^\]]*)\]\(([^)\s]+)(?:\s+""[^""]*"")?\)\s*$")] private static partial Regex ImageRx();
    [GeneratedRegex(@"^\s*([-*_])(\s*\1){2,}\s*$")] private static partial Regex DividerRx();

    /// <summary>Imports a file as a new page in <paramref name="sectionId"/> and saves it.</summary>
    public Page ImportFile(string path, string sectionId)
    {
        var text = File.ReadAllText(path);
        var page = Parse(text, Path.GetFileNameWithoutExtension(path), Path.GetDirectoryName(Path.GetFullPath(path)));
        page.SectionId = sectionId;
        page.SortOrder = _library.Store.GetPages(sectionId).Select(p => p.SortOrder).DefaultIfEmpty(-1).Max() + 1;
        _library.Store.SavePage(page);
        return page;
    }

    /// <summary>Parses Markdown into a page (not saved). Images are resolved relative to <paramref name="baseDirectory"/>.</summary>
    public Page Parse(string markdown, string fallbackTitle, string? baseDirectory = null)
    {
        var page = new Page { Title = fallbackTitle };
        var lines = markdown.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        int i = 0;

        // Skip YAML front matter.
        if (lines.Length > 0 && lines[0].Trim() == "---")
        {
            var end = Array.FindIndex(lines, 1, l => l.Trim() == "---");
            if (end > 0) i = end + 1;
        }
        while (i < lines.Length && string.IsNullOrWhiteSpace(lines[i])) i++;

        // A leading "# Title" becomes the page title, and deeper headings shift up one level.
        int shift = 0;
        if (i < lines.Length && HeadingRx().Match(lines[i]) is { Success: true } first && first.Groups[1].Length == 1)
        {
            page.Title = first.Groups[2].Value;
            shift = 1;
            i++;
        }

        var paragraph = new StringBuilder();
        void FlushParagraph()
        {
            if (paragraph.Length == 0) return;
            Add(page, BlockType.Paragraph, paragraph.ToString().TrimEnd());
            paragraph.Clear();
        }

        for (; i < lines.Length; i++)
        {
            var line = lines[i];
            if (string.IsNullOrWhiteSpace(line)) { FlushParagraph(); continue; }

            if (line.TrimStart().StartsWith("```") || line.TrimStart().StartsWith("~~~"))
            {
                FlushParagraph();
                var fence = line.TrimStart()[..3];
                var language = Commands.CodeLanguages.Normalize(line.TrimStart()[3..].Trim('`', '~', ' '));
                var code = new StringBuilder();
                for (i++; i < lines.Length && !lines[i].TrimStart().StartsWith(fence); i++)
                    code.Append(lines[i]).Append('\n');
                Add(page, BlockType.Code, code.ToString().TrimEnd('\n')).Language = language.Length > 0 ? language : null;
                continue;
            }

            if (line.Trim().StartsWith("$$"))
            {
                // Display math: "$$ x^2 $$" on one line, or "$$" ... "$$" fences.
                FlushParagraph();
                var t = line.Trim();
                if (t.Length > 4 && t.EndsWith("$$"))
                {
                    Add(page, BlockType.Math, t[2..^2].Trim());
                    continue;
                }
                var math = new StringBuilder(t[2..].Trim());
                for (i++; i < lines.Length && !lines[i].TrimEnd().EndsWith("$$"); i++)
                    math.Append(math.Length > 0 ? "\n" : "").Append(lines[i]);
                if (i < lines.Length)
                {
                    var tail = lines[i].TrimEnd()[..^2].Trim();
                    if (tail.Length > 0) math.Append(math.Length > 0 ? "\n" : "").Append(tail);
                }
                Add(page, BlockType.Math, math.ToString().Trim());
                continue;
            }

            if (line.TrimStart().StartsWith("<!--"))
            {
                // Comments (including our own handwriting notes) are skipped, possibly spanning lines.
                while (i < lines.Length && !lines[i].Contains("-->")) i++;
                continue;
            }

            Match m;
            if ((m = HeadingRx().Match(line)).Success)
            {
                FlushParagraph();
                var level = Math.Max(1, m.Groups[1].Length - shift);
                var type = level switch { 1 => BlockType.Heading1, 2 => BlockType.Heading2, _ => BlockType.Heading3 };
                Add(page, type, m.Groups[2].Value);
            }
            else if (DividerRx().IsMatch(line))
            {
                FlushParagraph();
                Add(page, BlockType.Divider, "");
            }
            else if ((m = ImageRx().Match(line)).Success)
            {
                FlushParagraph();
                AddImage(page, m.Groups[1].Value, m.Groups[2].Value, baseDirectory);
            }
            else if ((m = CheckRx().Match(line)).Success)
            {
                FlushParagraph();
                var b = Add(page, BlockType.Checklist, m.Groups[3].Value, Indent(m.Groups[1].Value));
                b.Checked = m.Groups[2].Value is "x" or "X";
            }
            else if ((m = BulletRx().Match(line)).Success)
            {
                FlushParagraph();
                Add(page, BlockType.Bullet, m.Groups[2].Value, Indent(m.Groups[1].Value));
            }
            else if ((m = NumberRx().Match(line)).Success)
            {
                FlushParagraph();
                Add(page, BlockType.Numbered, m.Groups[2].Value, Indent(m.Groups[1].Value));
            }
            else if (line.TrimStart().StartsWith('>'))
            {
                FlushParagraph();
                var quote = new StringBuilder();
                for (; i < lines.Length && lines[i].TrimStart().StartsWith('>'); i++)
                {
                    var q = lines[i].TrimStart()[1..];
                    quote.Append(q.StartsWith(' ') ? q[1..] : q).Append('\n');
                }
                i--;
                Add(page, BlockType.Quote, quote.ToString().TrimEnd());
            }
            else
            {
                // Markdown hard breaks ("  " at end) and soft wraps both become a newline inside the paragraph.
                paragraph.Append(line.TrimEnd()).Append('\n');
            }
        }
        FlushParagraph();

        if (page.Blocks.Count == 0) Add(page, BlockType.Paragraph, "");
        return page;
    }

    private static int Indent(string ws) => Math.Clamp(ws.Replace("\t", "    ").Length / 2, 0, 6);

    private static Block Add(Page page, BlockType type, string text, int indent = 0, bool raw = false)
    {
        var b = new Block { PageId = page.Id, Type = type, Text = text, Indent = indent, SortOrder = page.Blocks.Count };
        if (!raw && b.IsRich && type != BlockType.Divider)
        {
            var (plain, spans) = RichText.FromMarkdown(text);
            b.Text = plain;
            b.Spans = spans;
        }
        page.Blocks.Add(b);
        return b;
    }

    private void AddImage(Page page, string alt, string src, string? baseDirectory)
    {
        src = Uri.UnescapeDataString(src);
        if (TryDecodeDataUri(src, out var data, out var dataExt))
        {
            Add(page, BlockType.Image, alt).ImagePath = _library.SaveAttachment(data, dataExt);
            return;
        }
        // Network paths are never touched: even checking one sends the Windows sign-in hash to that server.
        string? full = src.StartsWith(@"\\") || src.StartsWith("//") ? null
            : Path.IsPathRooted(src) ? src
            : baseDirectory is not null ? Path.GetFullPath(Path.Combine(baseDirectory, src))
            : null;

        if (full is not null && File.Exists(full))
        {
            var ext = Path.GetExtension(full).ToLowerInvariant();
            if (ext is ".png" or ".jpg" or ".jpeg" or ".gif" or ".bmp" or ".webp")
            {
                var b = Add(page, BlockType.Image, alt);
                b.ImagePath = _library.ImportAttachment(full);
                return;
            }
        }
        // Remote or missing image: keep the reference as text so nothing is lost.
        Add(page, BlockType.Paragraph, $"![{alt}]({src})", raw: true);
    }

    /// <summary>Decodes an embedded "data:image/...;base64,..." picture, as written by a single-file export.</summary>
    public static bool TryDecodeDataUri(string src, out byte[] data, out string extension)
    {
        data = Array.Empty<byte>();
        extension = "";
        if (!src.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase)) return false;
        var comma = src.IndexOf(',');
        if (comma < 0) return false;
        var header = src[5..comma].ToLowerInvariant();
        if (!header.EndsWith(";base64")) return false;
        extension = header[..^7] switch
        {
            "image/png" => ".png",
            "image/jpeg" or "image/jpg" => ".jpg",
            "image/gif" => ".gif",
            "image/bmp" => ".bmp",
            "image/webp" => ".webp",
            _ => "",
        };
        if (extension.Length == 0) return false;
        try { data = Convert.FromBase64String(src[(comma + 1)..].Trim()); }
        catch (FormatException) { return false; }
        return data.Length > 0;
    }
}
