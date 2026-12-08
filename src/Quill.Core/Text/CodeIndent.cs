namespace Quill.Core.Text;

/// <summary>One change to a code block's text: remove <see cref="Remove"/> characters at <see cref="Position"/>, then insert <see cref="Insert"/>.</summary>
public readonly record struct TextEdit(int Position, int Remove, string Insert);

/// <summary>The edits for one Tab or Shift+Tab press (last position first, so they can be applied in order) and where the selection ends up.</summary>
public sealed record IndentResult(IReadOnlyList<TextEdit> Edits, int SelectionStart, int SelectionEnd);

/// <summary>
/// Tab and Shift+Tab inside a code block, as in a code editor. Indents are spaces (pasted tabs become spaces too).
/// Lines in the text are separated by "\n".
/// </summary>
public static class CodeIndent
{
    /// <summary>Spaces per indent level.</summary>
    public const int Width = 4;

    /// <summary>
    /// Tab with a caret (or a selection inside one line) puts spaces up to the next indent stop in place of the selection.
    /// Tab with a selection over several lines indents each of those lines. Shift+Tab removes one level (up to
    /// <see cref="Width"/> leading spaces, or a leading tab) from every line the caret or selection touches.
    /// </summary>
    public static IndentResult Apply(string text, int start, int end, bool outdent)
    {
        text ??= "";
        start = Math.Clamp(start, 0, text.Length);
        end = Math.Clamp(end, start, text.Length);

        var firstLine = LineStart(text, start);
        // A selection that ends at the very start of a line doesn't touch that line.
        var lastPos = end > start && end > 0 && text[end - 1] == '\n' ? end - 1 : end;
        var multiLine = text.IndexOf('\n', start, lastPos - start) >= 0;

        if (!outdent && !multiLine)
        {
            var column = start - firstLine;
            var spaces = new string(' ', Width - column % Width);
            return new IndentResult(new[] { new TextEdit(start, end - start, spaces) }, start + spaces.Length, start + spaces.Length);
        }

        var edits = new List<TextEdit>();
        var lineStart = firstLine;
        while (true)
        {
            if (outdent)
            {
                var remove = 0;
                if (lineStart < text.Length && text[lineStart] == '\t') remove = 1;
                else while (remove < Width && lineStart + remove < text.Length && text[lineStart + remove] == ' ') remove++;
                if (remove > 0) edits.Add(new TextEdit(lineStart, remove, ""));
            }
            else edits.Add(new TextEdit(lineStart, 0, new string(' ', Width)));

            var next = text.IndexOf('\n', lineStart);
            if (next < 0 || next >= lastPos) break;
            lineStart = next + 1;
        }
        edits.Reverse();

        // A caret or selection start at the very beginning of a line stays there when the line is indented,
        // unless the whole line is selected (then the selection grows to cover the new indent).
        var caretOnly = start == end;
        var newStart = Map(edits, start, keepBeforeInsert: !caretOnly && start == firstLine);
        var newEnd = caretOnly ? newStart : Map(edits, end, keepBeforeInsert: false);
        return new IndentResult(edits, newStart, newEnd);
    }

    private static int LineStart(string text, int pos) => pos == 0 ? 0 : text.LastIndexOf('\n', pos - 1) + 1;

    /// <summary>Where <paramref name="pos"/> moves to once the edits are made.</summary>
    private static int Map(IReadOnlyList<TextEdit> edits, int pos, bool keepBeforeInsert)
    {
        var result = pos;
        foreach (var e in edits)
        {
            if (e.Position > pos) continue;
            if (e.Position == pos && e.Remove == 0 && keepBeforeInsert) continue;
            result -= Math.Min(e.Remove, pos - e.Position);
            result += e.Insert.Length;
        }
        return result;
    }
}
