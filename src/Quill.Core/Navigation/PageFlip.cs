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

    private int _moved, _threshold = PageStep;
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
        _threshold = intoOtherFolder ? FolderStep : PageStep;
        if (Math.Abs(_moved) < _threshold) return false;
        _moved = 0;
        _lastFlip = nowMs;
        return true;
    }

    public void Reset() => _moved = 0;

    /// <summary>How far the scroll is towards the next flip: up to 1 forward, down to -1 back, 0 just after one.</summary>
    public double Progress => Math.Clamp((double)_moved / _threshold, -1, 1);

    /// <summary>A page on the page wheel, <paramref name="Offset"/> flips from the open one.</summary>
    /// <param name="First">Nothing comes before it in the notebook.</param>
    /// <param name="Last">Nothing comes after it in the notebook.</param>
    public sealed record Slice(int Offset, string PageId, string Title, string FolderId, string Folder, int Number, int Count, string Notebook, bool First, bool Last);

    /// <summary>The open page and up to <paramref name="reach"/> pages either side, in the order the wheel flips through them.</summary>
    public static List<Slice> Around(NotebookStore store, string pageId, int reach)
    {
        var slices = new List<Slice>();
        if (store.GetPageHeader(pageId) is not { } open || store.GetSection(open.SectionId) is not { } here) return slices;
        var notebook = store.GetNotebooks().Find(n => n.Id == here.NotebookId)?.Title ?? "";
        void Add(int offset, string id, Section folder)
        {
            var pages = store.GetPages(folder.Id);
            var i = pages.FindIndex(p => p.Id == id);
            if (i < 0) return;
            slices.Add(new Slice(offset, id, pages[i].DisplayTitle, folder.Id, folder.Title, i + 1, pages.Count, notebook,
                First: i == 0 && Neighbour(store, id, false) is null, Last: i == pages.Count - 1 && Neighbour(store, id, true) is null));
        }
        Add(0, pageId, here);
        foreach (var forward in new[] { true, false })
        {
            var at = pageId;
            for (var i = 1; i <= reach && Neighbour(store, at, forward) is { } next; i++)
            {
                Add(forward ? i : -i, next.Page.Id, next.Folder);
                at = next.Page.Id;
            }
        }
        return slices.OrderBy(s => s.Offset).ToList();
    }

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
