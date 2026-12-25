using Quill.Core.Model;
using Quill.Core.Storage;

namespace Quill.Core.Navigation;

/// <summary>
/// Turns mouse wheel movement at the window's left edge into page flips. Deliberately slow: a page takes two notches,
/// going on into another folder takes six, and a fast spin still flips only a few pages a second.
/// </summary>
public sealed class PageFlip
{
    /// <summary>Wheel movement needed, where one notch is 120.</summary>
    public const int PageStep = 240, FolderStep = 720;
    /// <summary>After a flip the wheel is ignored this long.</summary>
    public const int PauseMs = 220;
    /// <summary>A part-way scroll is forgotten after this long without moving.</summary>
    public const int ForgetMs = 1000;

    private int _moved;
    private long _lastMove = long.MinValue / 2, _lastFlip = long.MinValue / 2;

    /// <param name="delta">Wheel movement, positive for down (the next page).</param>
    /// <param name="intoOtherFolder">The next page that way is in another folder, which takes more scrolling.</param>
    /// <param name="nowMs">A steadily rising clock.</param>
    /// <returns>True when it's time to flip one page in the direction of <paramref name="delta"/>.</returns>
    public bool Scroll(int delta, bool intoOtherFolder, long nowMs)
    {
        if (delta == 0 || nowMs - _lastFlip < PauseMs) return false;
        if (nowMs - _lastMove > ForgetMs || Math.Sign(delta) != Math.Sign(_moved)) _moved = 0;
        _lastMove = nowMs;
        _moved += delta;
        if (Math.Abs(_moved) < (intoOtherFolder ? FolderStep : PageStep)) return false;
        _moved = 0;
        _lastFlip = nowMs;
        return true;
    }

    public void Reset() => _moved = 0;

    /// <summary>Part-way to a flip (false during the pause after one).</summary>
    public bool Moving => _moved != 0;

    /// <summary>
    /// The page after (or before) this one in its folder; past the folder's end, the first (or last) page of the nearest
    /// folder in the same notebook that has any. Null at the notebook's end.
    /// </summary>
    public static (Page Page, Section Folder, bool OtherFolder)? Neighbour(NotebookStore store, string pageId, bool forward)
    {
        if (store.GetPageHeader(pageId) is not { } page || store.GetSection(page.SectionId) is not { } folder) return null;
        var step = forward ? 1 : -1;
        var pages = store.GetPages(folder.Id);
        var i = pages.FindIndex(p => p.Id == pageId) + step;
        if (i >= 0 && i < pages.Count) return (pages[i], folder, false);

        var folders = store.GetSections(folder.NotebookId);
        for (var f = folders.FindIndex(s => s.Id == folder.Id) + step; f >= 0 && f < folders.Count; f += step)
            if (store.GetPages(folders[f].Id) is { Count: > 0 } others)
                return (forward ? others[0] : others[^1], folders[f], true);
        return null;
    }
}
