using System.Globalization;
using System.Text;
using System.Text.Json;
using Quill.Core.Model;

namespace Quill.Core.Storage;

/// <summary>
/// Reads and writes one page as a <c>.quill</c> file: UTF-8 JSON holding the page header, its blocks and ink.
/// <code>
/// { "format": "quill-page", "version": 1, "id": "…", "title": "…", "sort": 0, "created": "…", "updated": "…",
///   "annotations": [ strokes ], "blocks": [ { "id": "…", "type": "Paragraph", "text": "…", "strokes": [ … ] } ] }
/// </code>
/// Strokes use the compact <see cref="StrokeSerializer"/> format.
/// </summary>
public static class PageFile
{
    public const string Extension = ".quill";
    public const string Format = "quill-page";
    public const int Version = 1;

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
                if (!b.IsText)
                {
                    w.WriteNumber("height", Math.Round(b.Height, 2));
                    if (b.Strokes.Count > 0)
                    {
                        w.WritePropertyName("strokes");
                        w.WriteRawValue(StrokeSerializer.Serialize(b.Strokes), skipInputValidation: true);
                    }
                }
                if (b.ImagePath is not null)
                {
                    w.WriteString("image", b.ImagePath);
                    w.WriteNumber("imageWidth", b.ImageWidth);
                    w.WriteNumber("imageHeight", b.ImageHeight);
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
            if (headerOnly) return page;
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
                        Language = Str(el, "language"),
                        Indent = el.TryGetProperty("indent", out var ind) && ind.TryGetInt32(out var iv) ? iv : 0,
                        ImagePath = Str(el, "image"),
                        ImageWidth = Num(el, "imageWidth", 0),
                        ImageHeight = Num(el, "imageHeight", 0),
                    };
                    b.Height = Num(el, "height", b.Height);
                    if (el.TryGetProperty("strokes", out var st) && st.ValueKind == JsonValueKind.Array)
                        b.Strokes = StrokeSerializer.Deserialize(st);
                    page.Blocks.Add(b);
                }
            }
            return page;
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Not a Quill page: " + ex.Message, ex);
        }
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
