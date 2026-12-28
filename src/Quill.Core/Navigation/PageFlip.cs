using Quill.Core.Model;
using Quill.Core.Storage;

namespace Quill.Core.Navigation;

/// <summary>
/// Turns mouse wheel movement at the window's left edge into page flips. A page takes one notch, going on into another
/// folder takes three, and a fast spin is held to a pace where each page can still be seen.
/// </summary>
public sealed class PageFlip
{
    /// <summary>Wheel movement needed, where one notch is 120.</summary>
    public const int PageStep = 120, FolderStep = 360;
    /// <summary>After a flip the wheel is ignored this long.</summary>
    public const int PauseMs = 150;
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
        // Runs for every bit of scrolling, so each folder's pages are asked for once at most.
        var folders = store.GetSections(here.NotebookId);
        var listed = new List<Page>?[folders.Count];
        List<Page> Pages(int f) => listed[f] ??= store.GetPages(folders[f].Id);
        (int F, int I)? Next((int F, int I) at, int step)
        {
            var i = at.I + step;
            if (i >= 0 && i < Pages(at.F).Count) return (at.F, i);
            for (var f = at.F + step; f >= 0 && f < folders.Count; f += step)
                if (Pages(f).Count > 0) return (f, step > 0 ? 0 : Pages(f).Count - 1);
            return null;
        }
        void Add(int offset, (int F, int I) at)
        {
            var (folder, page) = (folders[at.F], Pages(at.F)[at.I]);
            slices.Add(new Slice(offset, page.Id, page.DisplayTitle, folder.Id, folder.Title, at.I + 1, Pages(at.F).Count, notebook,
                First: at.I == 0 && Next(at, -1) is null, Last: at.I == Pages(at.F).Count - 1 && Next(at, 1) is null));
        }
        var start = folders.FindIndex(f => f.Id == here.Id);
        var index = start < 0 ? -1 : Pages(start).FindIndex(p => p.Id == pageId);
        if (index < 0) return slices;
        Add(0, (start, index));
        foreach (var step in new[] { 1, -1 })
        {
            var at = (start, index);
            for (var i = 1; i <= reach && Next(at, step) is { } next; i++) Add(i * step, at = next);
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
