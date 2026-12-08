using Quill.Core.Model;
using Quill.Core.Storage;

namespace Quill.Core.Tests;

/// <summary>Notes kept in a synced folder (Google Drive, OneDrive, Dropbox) and moving the notes folder.</summary>
public class SyncFolderTests
{
    private static (Section Sec, Page Page) NewPage(Library lib, string text)
    {
        var nb = lib.Store.CreateNotebook("School");
        var sec = lib.Store.CreateSection(nb.Id, "Physics");
        var page = lib.Store.CreatePage(sec.Id, "Kinematics");
        page.Blocks[0].Text = text;
        lib.Store.SavePage(page);
        return (sec, lib.Store.LoadPage(page.Id)!);
    }

    /// <summary>What a sync app does: replaces the file with another PC's version.</summary>
    private static void EditElsewhere(Library lib, string pageId, string text)
    {
        var file = lib.Store.GetPath(pageId)!;
        var other = PageFile.Deserialize(File.ReadAllBytes(file));
        other.Blocks[0].Text = text;
        File.WriteAllBytes(file, PageFile.Serialize(other));
        File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddMinutes(5));
    }

    [Fact]
    public void SaveKeepsAnEditMadeOnAnotherDevice()
    {
        using var t = new TempLibrary();
        var store = t.Library.Store;
        var (sec, page) = NewPage(t.Library, "first");
        (string Title, string Copy)? conflict = null;
        store.SaveConflict = (title, copy) => conflict = (title, copy);

        EditElsewhere(t.Library, page.Id, "from my other PC");
        page.Blocks[0].Text = "from this PC";
        store.SavePage(page);

        Assert.Equal(("Kinematics", "Kinematics (other version)"), conflict);
        var pages = store.GetPages(sec.Id);
        Assert.Equal(2, pages.Count);
        Assert.Equal("from this PC", store.LoadPage(page.Id)!.Blocks[0].Text);
        var copy = pages.Single(p => p.Id != page.Id);
        Assert.Equal("Kinematics (other version)", copy.Title);
        Assert.Equal("from my other PC", store.LoadPage(copy.Id)!.Blocks[0].Text);
    }

    [Fact]
    public void OwnSavesAreNotConflicts()
    {
        using var t = new TempLibrary();
        var store = t.Library.Store;
        var (sec, page) = NewPage(t.Library, "one");
        var conflicts = 0;
        store.SaveConflict = (_, _) => conflicts++;
        for (int i = 0; i < 3; i++)
        {
            page.Blocks[0].Text = "edit " + i;
            store.SavePage(page, touch: true, preview: false);
            store.RefreshPreview(page.Id); // background preview writes must not look like someone else's edit
            store.Rescan();
        }
        page.Title = "Renamed";
        store.SavePage(page);
        Assert.Equal(0, conflicts);
        Assert.Single(store.GetPages(sec.Id));
        Assert.False(store.ChangedOnDisk(page.Id));
    }

    [Fact]
    public void ChangedOnDiskUntilReloaded()
    {
        using var t = new TempLibrary();
        var store = t.Library.Store;
        var (_, page) = NewPage(t.Library, "first");
        Assert.False(store.ChangedOnDisk(page.Id));
        EditElsewhere(t.Library, page.Id, "synced in");
        store.Rescan();
        Assert.True(store.ChangedOnDisk(page.Id));
        Assert.Equal("synced in", store.LoadPage(page.Id)!.Blocks[0].Text);
        Assert.False(store.ChangedOnDisk(page.Id));
    }

    [Fact]
    public void SyncCopyGetsTheNewIdNotTheOriginal()
    {
        using var t = new TempLibrary();
        var store = t.Library.Store;
        var (sec, page) = NewPage(t.Library, "original");
        var file = store.GetPath(page.Id)!;
        // "Kinematics (1)" sorts before "Kinematics" in a directory listing.
        var copyFile = Path.Combine(Path.GetDirectoryName(file)!, "Kinematics (1)" + PageFile.Extension);
        File.Copy(file, copyFile);
        store.Rescan();
        Assert.Equal(2, store.GetPages(sec.Id).Count);
        Assert.Equal(file, store.GetPath(page.Id));
    }

    [Fact]
    public void TargetForPutsNotesInASubfolderOfABusyFolder()
    {
        var root = Path.Combine(Path.GetTempPath(), "quill-target-" + Guid.NewGuid().ToString("N"));
        try
        {
            var empty = Directory.CreateDirectory(Path.Combine(root, "empty")).FullName;
            Assert.Equal(empty, NotesFolder.TargetFor(empty));

            var busy = Directory.CreateDirectory(Path.Combine(root, "My Drive")).FullName;
            Directory.CreateDirectory(Path.Combine(busy, "Photos"));
            Assert.Equal(Path.Combine(busy, "Quill"), NotesFolder.TargetFor(busy));

            var lib = Directory.CreateDirectory(Path.Combine(root, "synced")).FullName;
            Directory.CreateDirectory(Path.Combine(lib, ".quill"));
            Directory.CreateDirectory(Path.Combine(lib, "Notebook"));
            Assert.Equal(lib, NotesFolder.TargetFor(lib));
            Assert.True(NotesFolder.HasNotes(lib));
            Assert.False(NotesFolder.HasNotes(busy));
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    [Fact]
    public void ProblemRejectsFoldersThatOverlap()
    {
        var cur = Path.Combine(Path.GetTempPath(), "q-cur");
        var data = Path.Combine(Path.GetTempPath(), "q-data");
        Assert.NotNull(NotesFolder.Problem(cur, data, cur));
        Assert.NotNull(NotesFolder.Problem(cur, data, Path.Combine(cur, "sub")));
        Assert.NotNull(NotesFolder.Problem(cur, data, Path.Combine(data, "sub")));
        Assert.Null(NotesFolder.Problem(cur, data, Path.Combine(Path.GetTempPath(), "q-drive", "Quill")));
    }

    [Fact]
    public void OverrideRoundTripsAndDefaultClearsIt()
    {
        var data = Path.Combine(Path.GetTempPath(), "quill-data-" + Guid.NewGuid().ToString("N"));
        var def = Path.Combine(Path.GetTempPath(), "Documents", "Quill");
        var drive = Path.Combine(Path.GetTempPath(), "GoogleDrive", "Quill");
        try
        {
            Assert.Equal(def, NotesFolder.Resolve(data, def));
            NotesFolder.WriteOverride(data, drive, def);
            Assert.Equal(drive, NotesFolder.Resolve(data, def));
            NotesFolder.WriteOverride(data, def, def);
            Assert.Null(NotesFolder.ReadOverride(data));
        }
        finally { try { Directory.Delete(data, true); } catch { } }
    }

    [Fact]
    public void CopyLibraryKeepsPagesAndAttachments()
    {
        using var t = new TempLibrary();
        var (sec, page) = NewPage(t.Library, "move me");
        var att = t.Library.SaveAttachment(new byte[] { 1, 2, 3 }, "png");
        var dest = Path.Combine(Path.GetTempPath(), "quill-dest-" + Guid.NewGuid().ToString("N"), "Quill");
        try
        {
            Assert.True(NotesFolder.CopyLibrary(t.Root, dest) >= 2);
            using var moved = new Library(dest);
            Assert.Equal("move me", moved.Store.LoadPage(page.Id)!.Blocks[0].Text);
            Assert.Equal(sec.Id, moved.Store.GetPageHeader(page.Id)!.SectionId);
            Assert.True(File.Exists(moved.ResolveAttachment(att)));
            Assert.True(File.Exists(t.Library.Store.GetPath(page.Id))); // the old folder is left alone
            Assert.Throws<IOException>(() => NotesFolder.CopyLibrary(t.Root, dest));
        }
        finally { try { Directory.Delete(Path.GetDirectoryName(dest)!, true); } catch { } }
    }
}
