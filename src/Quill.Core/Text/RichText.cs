using System.Text;

namespace Quill.Core.Text;

/// <summary>Paragraph alignment of a text block.</summary>
public enum TextAlign
{
    Left = 0,
    Center = 1,
    Right = 2,
    Justify = 3,
}

/// <summary>
/// Inline character formatting. Null colour/size mean "the block's default" (which follows the theme and the
/// paragraph style), so plain text stays readable in light and dark mode.
/// </summary>
public sealed record TextStyle
{
    public bool Bold { get; init; }
    public bool Italic { get; init; }
    public bool Underline { get; init; }
    public bool Strikethrough { get; init; }
    /// <summary>Text colour (ARGB), or null for the default.</summary>
    public uint? Color { get; init; }
    /// <summary>Highlight (background) colour (ARGB), or null for none.</summary>
    public uint? Highlight { get; init; }
    /// <summary>Font size in DIPs, or null for the paragraph style's size.</summary>
    public double? Size { get; init; }
    /// <summary>Hyperlink target, or null.</summary>
    public string? Link { get; init; }

    public static readonly TextStyle Plain = new();

    public bool IsPlain => Equals(Plain);
}

/// <summary>A run of formatted characters inside a block's text: [<see cref="Start"/>, <see cref="Start"/> + <see cref="Length"/>).</summary>
public sealed record TextSpan(int Start, int Length, TextStyle Style)
{
    public int End => Start + Length;
}

/// <summary>Helpers for the formatting runs stored on text blocks.</summary>
public static class RichText
{
    /// <summary>
    /// Clips spans to the text, drops empty and plain runs, sorts them and merges neighbours with the same style.
    /// Overlaps are resolved in favour of the later span.
    /// </summary>
    public static List<TextSpan> Normalize(IEnumerable<TextSpan>? spans, int textLength)
    {
        var result = new List<TextSpan>();
        if (spans is null || textLength <= 0) return result;
        foreach (var s in spans.OrderBy(s => s.Start))
        {
            var start = Math.Clamp(s.Start, 0, textLength);
            var end = Math.Clamp(s.End, start, textLength);
            if (end <= start || s.Style.IsPlain) continue;
            if (result.Count > 0 && result[^1].End > start)
            {
                // Overlap: the later span wins; the earlier one keeps what's left on either side.
                var prev = result[^1];
                result.RemoveAt(result.Count - 1);
                if (start > prev.Start) result.Add(prev with { Length = start - prev.Start });
                AddOrMerge(result, new TextSpan(start, end - start, s.Style));
                if (prev.End > end) result.Add(prev with { Start = end, Length = prev.End - end });
                continue;
            }
            AddOrMerge(result, new TextSpan(start, end - start, s.Style));
        }
        return result;
    }

    private static void AddOrMerge(List<TextSpan> list, TextSpan span)
    {
        if (list.Count > 0 && list[^1].End == span.Start && list[^1].Style.Equals(span.Style))
            list[^1] = list[^1] with { Length = span.End - list[^1].Start };
        else
            list.Add(span);
    }

    /// <summary>The style of the character at <paramref name="index"/>.</summary>
    public static TextStyle StyleAt(IReadOnlyList<TextSpan> spans, int index)
    {
        foreach (var s in spans)
            if (index >= s.Start && index < s.End) return s.Style;
        return TextStyle.Plain;
    }

    /// <summary>The spans of the text range [<paramref name="start"/>, <paramref name="end"/>), shifted so the range starts at 0.</summary>
    public static List<TextSpan> Slice(IReadOnlyList<TextSpan> spans, int start, int end)
    {
        var result = new List<TextSpan>();
        foreach (var s in spans)
        {
            var a = Math.Max(s.Start, start);
            var b = Math.Min(s.End, end);
            if (b > a) result.Add(new TextSpan(a - start, b - a, s.Style));
        }
        return result;
    }

    /// <summary>Spans of the text <c>a + b</c>, where <paramref name="first"/> belongs to a text of length <paramref name="firstLength"/>.</summary>
    public static List<TextSpan> Concat(IReadOnlyList<TextSpan> first, int firstLength, IReadOnlyList<TextSpan> second) =>
        Normalize(first.Concat(second.Select(s => s with { Start = s.Start + firstLength })), firstLength + (second.Count == 0 ? 0 : second.Max(s => s.End)));

    /// <summary>
    /// Applies <paramref name="change"/> to the style of every character in [<paramref name="start"/>, <paramref name="end"/>)
    /// (plain characters included), leaving the rest alone.
    /// </summary>
    public static List<TextSpan> Restyle(IReadOnlyList<TextSpan> spans, int textLength, int start, int end, Func<TextStyle, TextStyle> change)
    {
        start = Math.Clamp(start, 0, textLength);
        end = Math.Clamp(end, start, textLength);
        var result = new List<TextSpan>();
        var pos = 0;
        void Add(int a, int b, TextStyle style)
        {
            // Split the run at the range edges and restyle the middle.
            var cuts = new[] { a, Math.Clamp(start, a, b), Math.Clamp(end, a, b), b };
            for (int i = 0; i < 3; i++)
            {
                if (cuts[i + 1] <= cuts[i]) continue;
                var inside = cuts[i] >= start && cuts[i + 1] <= end;
                result.Add(new TextSpan(cuts[i], cuts[i + 1] - cuts[i], inside ? change(style) : style));
            }
        }
        foreach (var s in Normalize(spans, textLength))
        {
            if (s.Start > pos) Add(pos, s.Start, TextStyle.Plain);
            Add(s.Start, s.End, s.Style);
            pos = s.End;
        }
        if (pos < textLength) Add(pos, textLength, TextStyle.Plain);
        return Normalize(result, textLength);
    }

    /// <summary>
    /// Moves runs along with a text edit, found by comparing <paramref name="oldText"/> and <paramref name="newText"/>
    /// (common prefix and suffix). Text typed inside a run joins it; text typed right after a run doesn't.
    /// </summary>
    public static List<TextSpan> TrackEdit(IReadOnlyList<TextSpan> spans, string oldText, string newText)
    {
        if (spans.Count == 0 || oldText == newText) return spans.ToList();
        var prefix = 0;
        var max = Math.Min(oldText.Length, newText.Length);
        while (prefix < max && oldText[prefix] == newText[prefix]) prefix++;
        var suffix = 0;
        while (suffix < max - prefix && oldText[oldText.Length - 1 - suffix] == newText[newText.Length - 1 - suffix]) suffix++;
        var oldEnd = oldText.Length - suffix;
        var inserted = newText.Length - suffix - prefix;
        var delta = newText.Length - oldText.Length;

        var result = new List<TextSpan>();
        foreach (var s in spans)
        {
            var a = s.Start < prefix ? s.Start : s.Start >= oldEnd ? s.Start + delta : prefix + inserted;
            var b = s.End <= prefix ? s.End : s.End >= oldEnd ? s.End + delta : prefix;
            if (b > a) result.Add(s with { Start = a, Length = b - a });
        }
        return Normalize(result, newText.Length);
    }

    /// <summary>
    /// The font size (null: the paragraph style's size) of every character of <paramref name="newText"/>, carried over
    /// from <paramref name="spans"/> (the runs of <paramref name="oldText"/>) through a text edit. The text editor can't
    /// be asked for sizes: it reports them rounded to whole screen pixels, so the number changes with the zoom level and
    /// screen scaling. Typed text takes <paramref name="typedSize"/> when <paramref name="hasTypedSize"/> (a size picked
    /// with the caret in place); otherwise the size of the character before it, or after it at the start.
    /// </summary>
    public static double?[] TrackSizes(IReadOnlyList<TextSpan> spans, string oldText, string newText, bool hasTypedSize = false, double? typedSize = null)
    {
        var old = new double?[oldText.Length];
        foreach (var s in Normalize(spans, oldText.Length))
            for (var i = s.Start; i < s.End; i++) old[i] = s.Style.Size;

        var prefix = 0;
        var max = Math.Min(oldText.Length, newText.Length);
        while (prefix < max && oldText[prefix] == newText[prefix]) prefix++;
        var suffix = 0;
        while (suffix < max - prefix && oldText[oldText.Length - 1 - suffix] == newText[newText.Length - 1 - suffix]) suffix++;
        var oldEnd = oldText.Length - suffix;
        var inserted = newText.Length - suffix - prefix;

        double? typed = hasTypedSize ? typedSize
            : prefix > 0 ? old[prefix - 1]
            : oldEnd < oldText.Length ? old[oldEnd]
            : null;
        var result = new double?[newText.Length];
        for (var i = 0; i < newText.Length; i++)
            result[i] = i < prefix ? old[i] : i < prefix + inserted ? typed : old[i - prefix - inserted + oldEnd];
        return result;
    }

    /// <summary>Gives every character of <paramref name="spans"/> (other formatting kept) the size from <paramref name="sizes"/>.</summary>
    public static List<TextSpan> WithSizes(IReadOnlyList<TextSpan> spans, IReadOnlyList<double?> sizes)
    {
        var length = sizes.Count;
        var styles = new TextStyle[length];
        Array.Fill(styles, TextStyle.Plain);
        foreach (var s in Normalize(spans, length))
            for (var i = s.Start; i < s.End; i++) styles[i] = s.Style;
        var result = new List<TextSpan>();
        for (var i = 0; i < length; i++)
            result.Add(new TextSpan(i, 1, styles[i] with { Size = sizes[i] }));
        return Normalize(result, length);
    }

    /// <summary>Splits the text into consecutive segments that each have one style (plain gaps included).</summary>
    public static IEnumerable<(int Start, int End, TextStyle Style)> Segments(string text, IReadOnlyList<TextSpan> spans)
    {
        var pos = 0;
        foreach (var s in Normalize(spans, text.Length))
        {
            if (s.Start > pos) yield return (pos, s.Start, TextStyle.Plain);
            yield return (s.Start, s.End, s.Style);
            pos = s.End;
        }
        if (pos < text.Length) yield return (pos, text.Length, TextStyle.Plain);
    }

    // =====================================================================================  Markdown

    /// <summary>Text with bold, italic, strikethrough and links written as Markdown. Other formatting is dropped.</summary>
    public static string ToMarkdown(string text, IReadOnlyList<TextSpan>? spans)
    {
        if (spans is null || spans.Count == 0) return text;
        var segments = Segments(text, spans).ToList();
        var sb = new StringBuilder();
        for (int i = 0; i < segments.Count;)
        {
            var link = segments[i].Style.Link;
            var j = i;
            var inner = new StringBuilder();
            while (j < segments.Count && segments[j].Style.Link == link)
            {
                var (start, end, style) = segments[j];
                inner.Append(Emphasize(text[start..end], style));
                j++;
            }
            if (link is null) sb.Append(inner);
            else sb.Append('[').Append(inner).Append("](").Append(link.Replace(" ", "%20").Replace(")", "%29")).Append(')');
            i = j;
        }
        return sb.ToString();
    }

    private static string Emphasize(string s, TextStyle style)
    {
        // Bold + italic is written "**_x_**" rather than "***x***", which reads back unambiguously.
        var marker = (style.Strikethrough ? "~~" : "") + (style.Bold ? "**" : "") + (style.Italic ? (style.Bold ? "_" : "*") : "");
        if (marker.Length == 0 || s.Trim().Length == 0) return s;
        // Markers can't sit against whitespace ("** bold**" isn't bold), so keep surrounding spaces outside.
        var lead = s.Length - s.TrimStart().Length;
        var trail = s.Length - s.TrimEnd().Length;
        var core = s.Trim();
        var close = new string(marker.Reverse().ToArray());
        return s[..lead] + marker + core + close + s[(s.Length - trail)..];
    }

    /// <summary>
    /// Parses inline Markdown: <c>**bold**</c>, <c>__bold__</c>, <c>*italic*</c>, <c>_italic_</c>, <c>~~strike~~</c>,
    /// <c>[text](url)</c> and backslash escapes. Anything else (code spans, HTML) is kept as typed.
    /// </summary>
    public static (string Text, List<TextSpan> Spans) FromMarkdown(string markdown)
    {
        var sb = new StringBuilder();
        var spans = new List<TextSpan>();
        Parse(markdown, TextStyle.Plain, sb, spans);
        return (sb.ToString(), Normalize(spans, sb.Length));
    }

    private static void Parse(string s, TextStyle style, StringBuilder sb, List<TextSpan> spans)
    {
        int i = 0;
        var runStart = sb.Length;
        void Flush()
        {
            if (sb.Length > runStart && !style.IsPlain) spans.Add(new TextSpan(runStart, sb.Length - runStart, style));
            runStart = sb.Length;
        }

        while (i < s.Length)
        {
            var c = s[i];
            if (c == '\\' && i + 1 < s.Length && "\\`*_[]()~#!".Contains(s[i + 1]))
            {
                sb.Append(s[i + 1]);
                i += 2;
                continue;
            }
            if (c == '`')
            {
                // Code span: copy verbatim, including the backticks.
                var close = s.IndexOf('`', i + 1);
                if (close > i)
                {
                    sb.Append(s, i, close - i + 1);
                    i = close + 1;
                    continue;
                }
            }
            if (c == '[' && (i == 0 || s[i - 1] != '!'))
            {
                var mid = FindClosingBracket(s, i);
                if (mid > i && mid + 1 < s.Length && s[mid + 1] == '(')
                {
                    var end = s.IndexOf(')', mid + 2);
                    if (end > mid + 1)
                    {
                        var url = s[(mid + 2)..end].Trim();
                        var space = url.IndexOf(' ');
                        if (space > 0) url = url[..space]; // drop a "title"
                        if (url.Length > 0)
                        {
                            Flush();
                            Parse(s[(i + 1)..mid], style with { Link = Uri.UnescapeDataString(url) }, sb, spans);
                            runStart = sb.Length;
                            i = end + 1;
                            continue;
                        }
                    }
                }
            }
            if (TryDelimiter(s, i, "**", out var close2) || TryDelimiter(s, i, "__", out close2))
            {
                Flush();
                Parse(s[(i + 2)..close2], style with { Bold = true }, sb, spans);
                runStart = sb.Length;
                i = close2 + 2;
                continue;
            }
            if (TryDelimiter(s, i, "~~", out var closeS))
            {
                Flush();
                Parse(s[(i + 2)..closeS], style with { Strikethrough = true }, sb, spans);
                runStart = sb.Length;
                i = closeS + 2;
                continue;
            }
            if (TryDelimiter(s, i, "*", out var close1) || TryDelimiter(s, i, "_", out close1))
            {
                Flush();
                Parse(s[(i + 1)..close1], style with { Italic = true }, sb, spans);
                runStart = sb.Length;
                i = close1 + 1;
                continue;
            }
            sb.Append(c);
            i++;
        }
        Flush();
    }

    private static int FindClosingBracket(string s, int open)
    {
        var depth = 0;
        for (int i = open; i < s.Length; i++)
        {
            if (s[i] == '\\') { i++; continue; }
            if (s[i] == '[') depth++;
            else if (s[i] == ']' && --depth == 0) return i;
        }
        return -1;
    }

    /// <summary>
    /// True if a run delimited by <paramref name="d"/> opens at <paramref name="i"/>: the opener is followed by a
    /// non-space, a matching closer follows a non-space, and underscores don't sit inside a word (snake_case).
    /// </summary>
    private static bool TryDelimiter(string s, int i, string d, out int close)
    {
        close = -1;
        if (string.CompareOrdinal(s, i, d, 0, d.Length) != 0) return false;
        var after = i + d.Length;
        if (after >= s.Length || char.IsWhiteSpace(s[after])) return false;
        // "**" must not be read as an empty italic run, and "***" starts with bold.
        if (d.Length == 1 && s[after] == d[0]) return false;
        var underscore = d[0] == '_';
        if (underscore && i > 0 && char.IsLetterOrDigit(s[i - 1])) return false;
        for (int j = after + 1; j <= s.Length - d.Length; j++)
        {
            if (s[j - 1] == '\\') continue;
            if (string.CompareOrdinal(s, j, d, 0, d.Length) != 0) continue;
            if (char.IsWhiteSpace(s[j - 1])) continue;
            // For single "*", skip a "**" closer that belongs to bold.
            if (d.Length == 1 && j + 1 < s.Length && s[j + 1] == d[0] && (j + 2 >= s.Length || s[j + 2] != d[0])) { j++; continue; }
            if (underscore && j + 1 < s.Length && char.IsLetterOrDigit(s[j + 1])) continue;
            close = j;
            return true;
        }
        return false;
    }
}

/// <summary>
/// The text and highlight colours offered by the formatting bar. Text colours are mid tones that read on light and
/// dark pages. Highlights are stored as their light-theme colour and drawn darker in dark mode.
/// </summary>
public static class TextPalette
{
    public static readonly (string Name, uint Argb)[] Text =
    {
        ("Gray", 0xFF80868B), ("Red", 0xFFD93025), ("Orange", 0xFFE8710A), ("Amber", 0xFFE3A008),
        ("Green", 0xFF1E8E3E), ("Teal", 0xFF129EAF), ("Blue", 0xFF1A73E8), ("Purple", 0xFF9334E6), ("Pink", 0xFFD01884),
    };

    public static readonly (string Name, uint Light, uint Dark)[] Highlight =
    {
        ("Yellow", 0xFFFFF59D, 0xFF5C5300), ("Green", 0xFFC8E6C9, 0xFF1E4620), ("Blue", 0xFFBBDEFB, 0xFF1A3A5C),
        ("Pink", 0xFFF8BBD0, 0xFF5C1F33), ("Orange", 0xFFFFE0B2, 0xFF5C3A10), ("Purple", 0xFFE1BEE7, 0xFF3F2350),
        ("Gray", 0xFFE0E0E0, 0xFF3A3A3A),
    };

    /// <summary>The palette text colour equal to <paramref name="argb"/>, or null for any other colour.</summary>
    public static uint? MatchText(uint argb) => Text.Any(c => c.Argb == argb) ? argb : null;

    /// <summary>The stored (light) highlight for a drawn colour from either theme, or null.</summary>
    public static uint? MatchHighlight(uint argb)
    {
        foreach (var h in Highlight)
            if (h.Light == argb || h.Dark == argb) return h.Light;
        return null;
    }

    public static uint HighlightFor(uint stored, bool dark)
    {
        if (!dark) return stored;
        foreach (var h in Highlight)
            if (h.Light == stored) return h.Dark;
        return stored;
    }
}
