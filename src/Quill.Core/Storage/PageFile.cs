using System.Globalization;
using System.Text;
using System.Text.Json;
using Quill.Core.Model;
using Quill.Core.Text;

namespace Quill.Core.Storage;

/// <summary>
/// Reads and writes one page as a <c>.quillnote</c> file: UTF-8 JSON holding the page header, its blocks and ink.
/// <code>
/// { "format": "quill-page", "version": 1, "id": "…", "title": "…", "sort": 0, "created": "…", "updated": "…",
///   "annotations": [ strokes ], "blocks": [ { "id": "…", "type": "Paragraph", "text": "…", "strokes": [ … ] } ] }
/// </code>
/// Strokes use the compact <see cref="StrokeSerializer"/> format.
/// <para>
/// <c>"preview"</c> (optional, right after <c>"updated"</c>) is a base64 PNG of the top of the page. The File Explorer
/// thumbnail handler (<c>src/Quill.Shell</c>) reads only that property, so it stays near the start of the file and is
/// written without JSON escapes.
/// </para>
/// <para>
/// Pages with <c>"annotations"</c> (write-over-text ink) also give each block <c>"layout": [top, height]</c>: where the
/// editor last laid it out, so exports can put the ink back over the right text. Older versions ignore it.
/// </para>
/// </summary>
public static class PageFile
{
    public const string Extension = ".quillnote";

    /// <summary>The extension pages had before 1.0. Renamed to <see cref="Extension"/> on the next scan.</summary>
    public const string LegacyExtension = ".quill";
    public const string Format = "quill-page";
    public const int Version = 1;
    public const string PreviewProperty = "preview";

    /// <summary>Per block: <c>"layout": [top, height]</c>, where the editor last laid it out (see <see cref="Block.Layout"/>).</summary>
    public const string LayoutProperty = "layout";
    /// <summary>Per block: <c>"joinNext": true</c> when its writing area was stretched over the next block (see <see cref="Block.JoinNext"/>).</summary>
    public const string JoinNextProperty = "joinNext";
    /// <summary>Page header: <c>"paged": true</c> (page layout) or <c>false</c> (pageless). Absent: the app's default (see <see cref="Page.Paged"/>).</summary>
    public const string PagedProperty = "paged";

    /// <summary>Page header: <c>"header": "corner"</c> or <c>"page"</c>. Absent: the app's default (see <see cref="Page.HeaderInCorner"/>).</summary>
    public const string HeaderProperty = "header";

    private static readonly JsonWriterOptions WriterOptions = new() { Indented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static byte[] Serialize(Page page)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, WriterOptions))
        {
            w.WriteStartObject();
            w.WriteString("format", Format);
            w.WriteNumber("version", Version);
            w.WriteString("id", page.Id);
            w.WriteString("title", page.Title);
            w.WriteNumber("sort", page.SortOrder);
            w.WriteString("created", S(page.CreatedAt));
            w.WriteString("updated", S(page.UpdatedAt));
            if (page.Preview is { Length: > 0 } preview) w.WriteBase64String(PreviewProperty, preview);
            if (page.HeaderInCorner is { } corner) w.WriteString(HeaderProperty, corner ? "corner" : "page");
            if (page.Paged is { } paged) w.WriteBoolean(PagedProperty, paged);
            w.WritePropertyName("annotations");
            w.WriteRawValue(StrokeSerializer.Serialize(page.Annotations), skipInputValidation: true);
            w.WriteStartArray("blocks");
            foreach (var b in page.Blocks)
            {
                w.WriteStartObject();
                w.WriteString("id", b.Id);
                w.WriteString("type", b.Type.ToString());
                if (!string.IsNullOrEmpty(b.Text)) w.WriteString("text", b.Text);
                if (b.Checked) w.WriteBoolean("checked", true);
                if (!string.IsNullOrEmpty(b.Language)) w.WriteString("language", b.Language);
                if (b.Indent != 0) w.WriteNumber("indent", b.Indent);
                if (b.Align != TextAlign.Left) w.WriteString("align", b.Align.ToString().ToLowerInvariant());
                if (Math.Abs(b.LineSpacing - 1) > 0.001) w.WriteNumber("lineSpacing", Math.Round(b.LineSpacing, 3));
                var spans = RichText.Normalize(b.Spans, b.Text.Length);
                if (spans.Count > 0) WriteSpans(w, spans);
                if (!b.IsText)
                {
                    w.WriteNumber("height", Math.Round(b.Height, 2));
                    if (b.Strokes.Count > 0)
                    {
                        w.WritePropertyName("strokes");
                        w.WriteRawValue(StrokeSerializer.Serialize(b.Strokes), skipInputValidation: true);
                    }
                }
                // Editor layout, only kept for pages with write-over-text ink (exports use it to place that ink).
                if (page.Annotations.Count > 0 && b.Layout is { } slot)
                {
                    w.WriteStartArray(LayoutProperty);
                    w.WriteNumberValue(Math.Round(slot.Top, 1));
                    w.WriteNumberValue(Math.Round(slot.Height, 1));
                    w.WriteEndArray();
                }
                if (b.JoinNext) w.WriteBoolean(JoinNextProperty, true);
                if (b.ImagePath is not null)
                {
                    w.WriteString("image", b.ImagePath);
                    w.WriteNumber("imageWidth", b.ImageWidth);
                    w.WriteNumber("imageHeight", b.ImageHeight);
                    if (b.DisplayWidth > 0) w.WriteNumber("displayWidth", Math.Round(b.DisplayWidth, 2));
                    if (b.PdfBlank) w.WriteBoolean("pdfBlank", true);
                    if (b.PdfPath is not null)
                    {
                        w.WriteString("pdf", b.PdfPath);
                        w.WriteNumber("pdfPage", b.PdfPage);
                        if (b.PdfName is not null) w.WriteString("pdfName", b.PdfName);
                    }
                }
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        return ms.ToArray();
    }

    /// <summary>Parses a page file. Throws <see cref="InvalidDataException"/> if it isn't one.</summary>
    public static Page Deserialize(ReadOnlySpan<byte> utf8, bool headerOnly = false)
    {
        try
        {
            var reader = new Utf8JsonReader(utf8, new JsonReaderOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            using var doc = JsonDocument.ParseValue(ref reader);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Not a Quill page.");
            var page = new Page
            {
                Id = Str(root, "id") is { Length: > 0 } id ? id : Notebook.NewId(),
                Title = Str(root, "title") ?? "",
                SortOrder = root.TryGetProperty("sort", out var so) && so.TryGetInt32(out var sv) ? sv : 0,
                CreatedAt = Date(root, "created"),
                UpdatedAt = Date(root, "updated"),
            };
            page.HeaderInCorner = Str(root, HeaderProperty) switch { "corner" => true, "page" => false, _ => null };
            if (root.TryGetProperty(PagedProperty, out var pg) && pg.ValueKind is JsonValueKind.True or JsonValueKind.False)
                page.Paged = pg.GetBoolean();
            if (headerOnly) return page;
            if (root.TryGetProperty(PreviewProperty, out var pv) && pv.ValueKind == JsonValueKind.String && pv.TryGetBytesFromBase64(out var png))
                page.Preview = png;
            if (root.TryGetProperty("annotations", out var ann) && ann.ValueKind == JsonValueKind.Array)
                page.Annotations = StrokeSerializer.Deserialize(ann);
            if (root.TryGetProperty("blocks", out var blocks) && blocks.ValueKind == JsonValueKind.Array)
            {
                int i = 0;
                foreach (var el in blocks.EnumerateArray())
                {
                    var b = new Block
                    {
                        Id = Str(el, "id") is { Length: > 0 } bid ? bid : Notebook.NewId(),
                        PageId = page.Id,
                        SortOrder = i++,
                        Type = ParseType(el),
                        Text = Str(el, "text") ?? "",
                        Checked = el.TryGetProperty("checked", out var ch) && ch.ValueKind == JsonValueKind.True,
                        JoinNext = el.TryGetProperty(JoinNextProperty, out var jn) && jn.ValueKind == JsonValueKind.True,
                        Language = Str(el, "language"),
                        Indent = el.TryGetProperty("indent", out var ind) && ind.TryGetInt32(out var iv) ? iv : 0,
                        ImagePath = Str(el, "image"),
                        ImageWidth = Num(el, "imageWidth", 0),
                        ImageHeight = Num(el, "imageHeight", 0),
                        PdfPath = Str(el, "pdf"),
                        PdfPage = el.TryGetProperty("pdfPage", out var pp) && pp.TryGetInt32(out var ppv) ? ppv : 0,
                        PdfName = Str(el, "pdfName"),
                        PdfBlank = el.TryGetProperty("pdfBlank", out var blank) && blank.ValueKind == JsonValueKind.True,
                        DisplayWidth = Math.Max(0, Num(el, "displayWidth", 0)),
                    };
                    b.Height = Num(el, "height", b.Height);
                    b.LineSpacing = Math.Clamp(Num(el, "lineSpacing", 1), 0.5, 4);
                    if (Str(el, "align") is { } al && Enum.TryParse<TextAlign>(al, ignoreCase: true, out var align)) b.Align = align;
                    if (el.TryGetProperty("spans", out var sp) && sp.ValueKind == JsonValueKind.Array)
                        b.Spans = RichText.Normalize(ReadSpans(sp), b.Text.Length);
                    if (el.TryGetProperty(LayoutProperty, out var lay) && lay.ValueKind == JsonValueKind.Array && lay.GetArrayLength() == 2
                        && lay[0].TryGetDouble(out var top) && lay[1].TryGetDouble(out var lh) && double.IsFinite(top) && double.IsFinite(lh) && lh >= 0)
                        b.Layout = new EditorSlot(top, lh);
                    if (el.TryGetProperty("strokes", out var st) && st.ValueKind == JsonValueKind.Array)
                        b.Strokes = StrokeSerializer.Deserialize(st);
                    page.Blocks.Add(b);
                }
            }
            return page;
        }
        // Valid JSON can still hold the wrong kind of value (text where a number goes): one damaged file must never be
        // more than an unreadable page.
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
            throw new InvalidDataException("Not a Quill page: " + ex.Message, ex);
        }
    }

    /// <summary>True if the file bytes already carry a <c>"preview"</c> picture (a quick text check, no parsing).</summary>
    public static bool HasPreview(ReadOnlySpan<byte> utf8)
    {
        // The property is written right after the header, so it is near the start whenever it exists.
        var head = utf8[..Math.Min(utf8.Length, 4096)];
        return head.IndexOf("\"preview\":"u8) >= 0;
    }

    /// <summary>
    /// Reads just the <c>"preview"</c> picture from the start of a page file, without reading or parsing the ink and
    /// text after it. Null if the file has none.
    /// </summary>
    public static byte[]? ReadPreview(Stream file)
    {
        var data = new byte[4096];
        int length = 0, start = -1, scanned = 0;
        while (true)
        {
            if (length == data.Length) Array.Resize(ref data, data.Length * 2);
            var read = file.Read(data, length, data.Length - length);
            length += read;
            if (start < 0)
            {
                // Wait for the whole head (see HasPreview) unless the file is shorter.
                if (read > 0 && length < 4096) continue;
                var head = data.AsSpan(0, Math.Min(length, 4096));
                var key = head.IndexOf("\"preview\":"u8);
                if (key < 0) return null;
                var after = key + "\"preview\":"u8.Length;
                var quote = data.AsSpan(after, length - after).IndexOf((byte)'"');
                if (quote < 0) return null;
                start = scanned = after + quote + 1;
            }
            var end = data.AsSpan(scanned, length - scanned).IndexOf((byte)'"');
            if (end >= 0)
            {
                var png = new byte[(scanned + end - start) / 4 * 3 + 3];
                var ok = System.Buffers.Text.Base64.DecodeFromUtf8(data.AsSpan(start, scanned + end - start), png, out _, out var written)
                         == System.Buffers.OperationStatus.Done;
                return ok && written > 0 ? png[..written] : null;
            }
            scanned = length;
            if (read == 0) return null;
        }
    }

    /// <summary>
    /// Formatting runs: <c>"spans": [ { "s": 0, "n": 5, "b": true, "i": true, "u": true, "x": true,
    /// "color": "#FFRRGGBB", "bg": "#FFRRGGBB", "size": 18, "link": "https://…" } ]</c>. Only set properties are written.
    /// </summary>
    private static void WriteSpans(Utf8JsonWriter w, List<TextSpan> spans)
    {
        w.WriteStartArray("spans");
        foreach (var span in spans)
        {
            var st = span.Style;
            w.WriteStartObject();
            w.WriteNumber("s", span.Start);
            w.WriteNumber("n", span.Length);
            if (st.Bold) w.WriteBoolean("b", true);
            if (st.Italic) w.WriteBoolean("i", true);
            if (st.Underline) w.WriteBoolean("u", true);
            if (st.Strikethrough) w.WriteBoolean("x", true);
            if (st.Color is { } c) w.WriteString("color", Hex(c));
            if (st.Highlight is { } h) w.WriteString("bg", Hex(h));
            if (st.Size is { } size) w.WriteNumber("size", Math.Round(size, 2));
            if (st.Link is { } link) w.WriteString("link", link);
            w.WriteEndObject();
        }
        w.WriteEndArray();
    }

    private static List<TextSpan> ReadSpans(JsonElement array)
    {
        var list = new List<TextSpan>();
        foreach (var el in array.EnumerateArray())
        {
            if (el.ValueKind != JsonValueKind.Object) continue;
            var start = (int)Num(el, "s", -1);
            var length = (int)Num(el, "n", 0);
            if (start < 0 || length <= 0) continue;
            var style = new TextStyle
            {
                Bold = Bool(el, "b"),
                Italic = Bool(el, "i"),
                Underline = Bool(el, "u"),
                Strikethrough = Bool(el, "x"),
                Color = ParseHex(Str(el, "color")),
                Highlight = ParseHex(Str(el, "bg")),
                Size = el.TryGetProperty("size", out var sz) && sz.ValueKind == JsonValueKind.Number ? Math.Clamp(sz.GetDouble(), 4, 200) : null,
                Link = Str(el, "link") is { Length: > 0 } l ? l : null,
            };
            list.Add(new TextSpan(start, length, style));
        }
        return list;
    }

    private static bool Bool(JsonElement el, string name) => el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    private static string Hex(uint argb) => "#" + argb.ToString("X8", CultureInfo.InvariantCulture);

    private static uint? ParseHex(string? s)
    {
        if (s is null) return null;
        s = s.TrimStart('#');
        if (s.Length == 6) s = "FF" + s;
        return s.Length == 8 && uint.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v) ? v : null;
    }

    /// <summary>Searchable text of a page (typed text plus recognised handwriting).</summary>
    public static string BodyText(Page page)
    {
        var body = new StringBuilder();
        foreach (var b in page.Blocks)
            if (!string.IsNullOrWhiteSpace(b.Text)) body.AppendLine(b.Text);
        return body.ToString();
    }

    private static BlockType ParseType(JsonElement el)
    {
        if (!el.TryGetProperty("type", out var t)) return BlockType.Paragraph;
        if (t.ValueKind == JsonValueKind.Number && t.TryGetInt32(out var n)) return (BlockType)n;
        return Enum.TryParse<BlockType>(t.GetString(), ignoreCase: true, out var bt) ? bt : BlockType.Paragraph;
    }

    private static string? Str(JsonElement el, string name) =>
        el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static double Num(JsonElement el, string name, double fallback) =>
        el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : fallback;

    private static DateTimeOffset Date(JsonElement el, string name) =>
        Str(el, name) is { } s && DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var d) ? d : DateTimeOffset.UtcNow;

    internal static string S(DateTimeOffset d) => d.ToString("O", CultureInfo.InvariantCulture);
}
