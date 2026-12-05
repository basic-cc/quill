using Quill.Core.Model;

namespace Quill.Core.Commands;

public enum SlashAction
{
    /// <summary>Turn the block into <see cref="SlashCommand.BlockType"/> (or add one below if the block has text).</summary>
    Block,
    DrawingArea,
    /// <summary>Pick a date from a calendar and insert it as text.</summary>
    PickDate,
    InsertToday,
    InsertTomorrow,
    InsertYesterday,
    InsertTime,
}

/// <summary>One entry in the "/" menu.</summary>
public sealed record SlashCommand(string Title, string Description, string Glyph, SlashAction Action, BlockType BlockType, params string[] Keywords);

/// <summary>The Notion-style "/" command list and its filtering.</summary>
public static class SlashCommands
{
    public static IReadOnlyList<SlashCommand> All { get; } = new SlashCommand[]
    {
        new("Text", "Plain paragraph", "", SlashAction.Block, BlockType.Paragraph, "paragraph", "plain", "normal"),
        new("Heading 1", "Big section heading", "", SlashAction.Block, BlockType.Heading1, "h1", "title", "#"),
        new("Heading 2", "Medium section heading", "", SlashAction.Block, BlockType.Heading2, "h2", "subtitle", "##"),
        new("Heading 3", "Small section heading", "", SlashAction.Block, BlockType.Heading3, "h3", "###"),
        new("Bulleted list", "A simple bulleted list", "", SlashAction.Block, BlockType.Bullet, "bullet", "ul", "unordered", "-"),
        new("Numbered list", "A list with numbering", "", SlashAction.Block, BlockType.Numbered, "number", "ol", "ordered", "1."),
        new("Checklist", "Track tasks with checkboxes", "", SlashAction.Block, BlockType.Checklist, "todo", "to-do", "task", "check", "[]"),
        new("Quote", "Capture a quote", "", SlashAction.Block, BlockType.Quote, "blockquote", "citation", ">"),
        new("Code", "Monospaced code block", "", SlashAction.Block, BlockType.Code, "code", "snippet", "program", "```"),
        new("Math equation", "LaTeX, rendered as you type", "", SlashAction.Block, BlockType.Math, "latex", "tex", "equation", "formula", "katex", "$$"),
        new("Divider", "Separate sections with a line", "", SlashAction.Block, BlockType.Divider, "line", "hr", "rule", "separator", "---"),
        new("Drawing area", "A space to write or draw with the pen", "", SlashAction.DrawingArea, BlockType.Ink, "ink", "handwriting", "draw", "sketch", "pen", "canvas"),
        new("Date", "Pick a date from a calendar", "", SlashAction.PickDate, BlockType.Paragraph, "calendar", "day", "due", "deadline", "remind"),
        new("Today", "Insert today's date", "", SlashAction.InsertToday, BlockType.Paragraph, "date", "now"),
        new("Tomorrow", "Insert tomorrow's date", "", SlashAction.InsertTomorrow, BlockType.Paragraph, "date"),
        new("Yesterday", "Insert yesterday's date", "", SlashAction.InsertYesterday, BlockType.Paragraph, "date"),
        new("Time", "Insert the current time", "", SlashAction.InsertTime, BlockType.Paragraph, "clock", "now", "timestamp"),
    };

    /// <summary>
    /// Commands matching <paramref name="query"/> (the text typed after "/"), best first: title prefix, then word
    /// prefix, then keyword prefix, then any substring. An empty query returns everything in menu order.
    /// </summary>
    public static IReadOnlyList<SlashCommand> Filter(string query)
    {
        query = (query ?? "").Trim();
        if (query.Length == 0) return All;
        var scored = new List<(SlashCommand Cmd, int Score, int Order)>();
        for (int i = 0; i < All.Count; i++)
        {
            var c = All[i];
            var score = Score(c, query);
            if (score > 0) scored.Add((c, score, i));
        }
        return scored.OrderByDescending(x => x.Score).ThenBy(x => x.Order).Select(x => x.Cmd).ToList();
    }

    private static int Score(SlashCommand c, string q)
    {
        const StringComparison ic = StringComparison.OrdinalIgnoreCase;
        if (c.Title.Equals(q, ic)) return 100;
        if (c.Keywords.Any(k => k.Equals(q, ic))) return 90;
        if (c.Title.StartsWith(q, ic)) return 80;
        if (c.Title.Split(' ').Any(w => w.StartsWith(q, ic))) return 60;
        if (c.Keywords.Any(k => k.StartsWith(q, ic))) return 50;
        if (c.Title.Contains(q, ic)) return 30;
        if (c.Description.Contains(q, ic)) return 10;
        return 0;
    }

    /// <summary>The date format inserted by the date commands, e.g. "Saturday, December 5, 2026".</summary>
    public static string FormatDate(DateTime date) => date.ToString("dddd, MMMM d, yyyy");

    /// <summary>
    /// Finds an open slash command at <paramref name="caret"/>: a "/" at the start of the text or after whitespace,
    /// followed by at most a short query with no newline. Returns the index of the "/" or -1.
    /// </summary>
    public static int FindTrigger(string text, int caret)
    {
        if (caret <= 0 || caret > text.Length) return -1;
        for (int i = caret - 1; i >= 0 && caret - i <= 24; i--)
        {
            var ch = text[i];
            if (ch == '\n' || ch == '\r') return -1;
            if (ch == '/')
            {
                if (i > 0 && !char.IsWhiteSpace(text[i - 1])) return -1;
                var query = text.Substring(i + 1, caret - i - 1);
                // "/ " right after the slash closes the menu; allow spaces inside ("/heading 1").
                if (query.StartsWith(' ') || query.Contains("  ")) return -1;
                return i;
            }
        }
        return -1;
    }
}
