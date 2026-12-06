namespace Quill.Core.Home;

/// <summary>One release note: a <c>## heading</c> in CHANGELOG.md and the bullets under it.</summary>
public sealed record ChangelogEntry(string Date, string Title, IReadOnlyList<string> Items);

/// <summary>
/// Reads CHANGELOG.md (embedded in the app) for the Home page's Changelog widget. Format:
/// <code>
/// ## 2026-12-06 · Home page widgets
/// - Statistics, recent notes, changelog and feedback on a page of draggable widgets.
/// </code>
/// The date before " · " is optional. Lines that aren't headings or bullets are ignored; a bullet's continuation
/// lines (indented) are joined onto it.
/// </summary>
public static class Changelog
{
    public static List<ChangelogEntry> Parse(string markdown)
    {
        var entries = new List<ChangelogEntry>();
        string? date = null, title = null;
        var items = new List<string>();

        void Flush()
        {
            if (title is not null) entries.Add(new ChangelogEntry(date ?? "", title, items.ToList()));
            items.Clear();
        }

        foreach (var raw in markdown.Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.TrimEnd();
            if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                Flush();
                var heading = line[3..].Trim();
                var sep = heading.IndexOf(" · ", StringComparison.Ordinal);
                if (sep < 0) sep = heading.IndexOf(" - ", StringComparison.Ordinal);
                (date, title) = sep > 0 ? (heading[..sep].Trim(), heading[(sep + 3)..].Trim()) : ("", heading);
            }
            else if (title is null) continue;
            else if (line.TrimStart().StartsWith("- ", StringComparison.Ordinal) || line.TrimStart().StartsWith("* ", StringComparison.Ordinal))
                items.Add(StripMarkdown(line.TrimStart()[2..].Trim()));
            else if (line.Length > 0 && char.IsWhiteSpace(line[0]) && items.Count > 0)
                items[^1] += " " + StripMarkdown(line.Trim());
        }
        Flush();
        return entries;
    }

    /// <summary>Drops the bits of inline Markdown that would show as clutter in plain text: **, `, and [text](link).</summary>
    public static string StripMarkdown(string s)
    {
        s = s.Replace("**", "").Replace("`", "");
        var sb = new System.Text.StringBuilder(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            if (s[i] == '[')
            {
                var close = s.IndexOf("](", i, StringComparison.Ordinal);
                var end = close > 0 ? s.IndexOf(')', close) : -1;
                if (close > 0 && end > 0)
                {
                    sb.Append(s, i + 1, close - i - 1);
                    i = end;
                    continue;
                }
            }
            sb.Append(s[i]);
        }
        return sb.ToString();
    }
}
