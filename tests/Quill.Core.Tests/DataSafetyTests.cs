using System.IO.Compression;
using System.Text;
using Quill.Core;
using Quill.Core.Backup;
using Quill.Core.Model;
using Quill.Core.Storage;
using Xunit;

namespace Quill.Core.Tests;

/// <summary>Ways notes could get lost: damaged files, Quill closed at a bad moment, locked files, bad backups.</summary>
public class DataSafetyTests
{
    private static Page Sample(Library lib, string text = "hello")
    {
        var nb = lib.Store.CreateNotebook("School");
        var page = lib.Store.CreatePage(lib.Store.CreateSection(nb.Id, "Physics").Id, "One");
        page.Blocks[0].Text = text;
        page.Blocks.Add(new Block { Type = BlockType.Ink, Strokes = { new Stroke { Points = { new(1, 2, 0.5f), new(3, 4, 0.5f) } } } });
        lib.Store.SavePage(page);
        return page;
    }

    private static List<string> PagesIn(BackupInfo backup)
    {
        using var zip = ZipFile.OpenRead(backup.Path);
        return zip.Entries.Where(e => e.Name.EndsWith(PageFile.Extension)).Select(e => e.Name).ToList();
    }

    [Fact]
    public void DamagedPagesAreUnreadableAndNothingWorse()
    {
        using var t = new TempLibrary();
        var good = File.ReadAllText(t.Library.Store.GetPath(Sample(t.Library).Id)!);
        var damaged = new List<string>
        {
            "", "[]", new('\0', 500), good[..(good.Length / 2)],
            good.Replace("\"sort\": 0", "\"sort\": \"x\""), good.Replace("\"c\":", "\"c\":-"),
            good.Replace("\"blocks\": [", "\"blocks\": [1,"), good.Replace("hello", "\\ud800"),
        };
        var rng = new Random(5);
        for (var i = 0; i < 1000; i++)
        {
            var chars = good.ToCharArray();
            chars[rng.Next(chars.Length)] = (char)rng.Next(32, 127);
            damaged.Add(new string(chars));
        }
        foreach (var text in damaged)
            try { PageFile.Deserialize(Encoding.UTF8.GetBytes(text)); }
            catch (InvalidDataException) { /* the only error the rest of Quill expects */ }
    }

    [Fact]
    public void ADamagedPageDoesNotStopTheOthersFromOpening()
    {
        using var t = new TempLibrary();
        var page = Sample(t.Library);
        var other = t.Library.Store.CreatePage(page.SectionId, "Two");
        var file = t.Library.Store.GetPath(page.Id)!;
        var damaged = File.ReadAllText(file).Replace("\"sort\": 0", "\"sort\": \"x\"");
        File.WriteAllText(file, damaged);

        t.Library.Refresh();
        Assert.Equal(file, Assert.Single(t.Library.Store.UnreadableFiles));
        Assert.NotNull(t.Library.Store.LoadPage(other.Id));
        Assert.Equal(damaged, File.ReadAllText(file)); // left as it was, for repairing by hand
    }

    [Fact]
    public void APageSetAsideByAnInterruptedRenameComesBack()
    {
        using var t = new TempLibrary();
        var page = Sample(t.Library);
        var file = t.Library.Store.GetPath(page.Id)!;
        File.Move(file, file + ".old");
        t.Library.Refresh();
        Assert.Equal("hello", t.Library.Store.LoadPage(page.Id)!.Blocks[0].Text);

        // But not one whose page is still there under its new name.
        File.Copy(file, Path.Combine(Path.GetDirectoryName(file)!, "Before.quillnote.old"));
        t.Library.Refresh();
        Assert.Single(t.Library.Store.GetPages(page.SectionId));
    }

    [Fact]
    public void RenamingNeverLeavesTheOldFileOrASecondPage()
    {
        using var t = new TempLibrary();
        var page = Sample(t.Library);
        foreach (var title in new[] { "Two", "two", "Three" }) // "two": only the case changes
        {
            page.Title = title;
            t.Library.Store.SavePage(page);
            Assert.Equal(title + PageFile.Extension, Path.GetFileName(Assert.Single(
                Directory.GetFiles(Path.GetDirectoryName(t.Library.Store.GetPath(page.Id)!)!, "*" + PageFile.Extension + "*"))));
        }
    }

    [Fact]
    public void ALockedPageKeepsItsUnsavedChangesAsAnotherPage()
    {
        using var t = new TempLibrary();
        var page = Sample(t.Library);
        page.Blocks[0].Text = "newer";
        var kept = t.Library.Store.KeepUnsaved(page, Path.Combine(t.Root, "fallback"));
        Assert.Equal("One (unsaved changes).quillnote", Path.GetFileName(kept));
        var pages = t.Library.Store.GetPages(page.SectionId);
        Assert.Equal(2, pages.Count);
        Assert.Equal(new[] { "hello", "newer" }, pages.Select(p => t.Library.Store.LoadPage(p.Id)!.Blocks[0].Text).Order());

        // Its folder is gone: into the other one.
        page.SectionId = "gone";
        Assert.StartsWith(Path.Combine(t.Root, "fallback"), t.Library.Store.KeepUnsaved(page, Path.Combine(t.Root, "fallback")));
    }

    [Fact]
    public void BackupsHaveTheNotesEvenWhenTheyGoIntoAFolderAboveOrAmongThem()
    {
        using var t = new TempLibrary();
        Sample(t.Library);
        foreach (var folder in new[] { t.Root, Path.GetDirectoryName(t.Root)!, Path.Combine(t.Root, "School") })
        {
            var backup = new BackupService(t.Library, folder).CreateBackup(prune: false);
            try
            {
                Assert.Equal("One.quillnote", Assert.Single(PagesIn(backup)));
                using var zip = ZipFile.OpenRead(backup.Path);
                Assert.DoesNotContain(zip.Entries, e => e.Name.EndsWith(".zip")); // earlier backups aren't backed up
            }
            finally { if (folder != t.Root) File.Delete(backup.Path); }
        }
    }

    [Fact]
    public void ABackupMissingALockedPageSaysSoAndKeepsOlderOnes()
    {
        using var t = new TempLibrary();
        var file = t.Library.Store.GetPath(Sample(t.Library).Id)!;
        var svc = new BackupService(t.Library, Path.Combine(t.Root, "backups")) { KeepCount = 1 };
        var full = svc.CreateBackup();
        using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Equal(file, Assert.Single(svc.CreateBackup().Skipped));
            Assert.True(File.Exists(full.Path));
            // Restoring would delete a page that isn't in the safety backup.
            Assert.Throws<IOException>(() => svc.Restore(full.Path));
        }
        Assert.True(File.Exists(file));
        Assert.Empty(svc.CreateBackup().Skipped);
        Assert.Single(svc.ListBackups());
    }

    [Fact]
    public void ADamagedBackupIsRefusedBeforeAnythingChanges()
    {
        using var t = new TempLibrary();
        var page = Sample(t.Library);
        File.WriteAllBytes(Path.Combine(t.Library.AttachmentsPath, "a.png"), Enumerable.Range(0, 5000).Select(i => (byte)(i * 7919 >> 3)).ToArray());
        var svc = new BackupService(t.Library, Path.Combine(t.Root, "backups"));
        var backup = svc.CreateBackup();
        var bytes = File.ReadAllBytes(backup.Path);
        page.Blocks[0].Text = "newer";
        t.Library.Store.SavePage(page);

        var rng = new Random(3);
        var refused = 0;
        for (var i = 0; i < 40; i++)
        {
            var bad = (byte[])bytes.Clone();
            bad[rng.Next(bad.Length / 2)] ^= 0x5A;
            File.WriteAllBytes(backup.Path, bad);
            try { svc.Restore(backup.Path); }
            catch (InvalidDataException)
            {
                refused++;
                Assert.Equal("newer", t.Library.Store.LoadPage(page.Id)!.Blocks[0].Text);
                continue;
            }
            // The byte didn't matter: everything came back whole.
            Assert.Equal("hello", t.Library.Store.LoadPage(page.Id)!.Blocks[0].Text);
            t.Library.Store.SavePage(page);
        }
        Assert.True(refused > 20);
    }

    // ------------------------------------------------------------------ saving in the background

    /// <summary>Makes every write of the page fail, as when a sync app has its file locked, until it's disposed.</summary>
    private sealed class Blocked : IDisposable
    {
        private readonly string _path;
        public Blocked(Library lib, string pageId) => Directory.CreateDirectory(_path = lib.Store.GetPath(pageId)! + ".tmp");
        public void Dispose() => Directory.Delete(_path);
    }

    [Fact]
    public void ASnapshotIsSavedAsItWasWhenTaken()
    {
        using var t = new TempLibrary();
        var page = Sample(t.Library);
        page.Blocks[0].Text = "first";
        var copy = page.Snapshot();
        page.Blocks[0].Text = "second";
        page.Blocks[1].Strokes[0].Points.Add(new(9, 9, 0.5f));
        page.Blocks.Add(new Block { Text = "later" });

        Assert.True(t.Library.Store.SaveSnapshot(copy));

        var saved = t.Library.Store.LoadPage(page.Id)!;
        Assert.Equal(new[] { "first", "" }, saved.Blocks.Select(b => b.Text));
        Assert.Equal(page.Blocks.Take(2).Select(b => b.Id), saved.Blocks.Select(b => b.Id));
        Assert.Equal(2, saved.Blocks[1].Strokes[0].Points.Count);
    }

    [Fact]
    public void ASnapshotOfADeletedPageDoesNotBringItBack()
    {
        using var t = new TempLibrary();
        var page = Sample(t.Library);
        t.Library.Store.DeletePage(page.Id);
        Assert.False(t.Library.Store.SaveSnapshot(page.Snapshot()));
        t.Library.Store.Rescan();
        Assert.Null(t.Library.Store.LoadPage(page.Id));
    }

    [Fact]
    public async Task ALockedPageIsTriedAgainWithoutHoldingUpTheRest()
    {
        using var t = new TempLibrary();
        var store = t.Library.Store;
        var page = Sample(t.Library);
        page.Blocks[0].Text = "newer";
        Task<bool> saving;
        using (new Blocked(t.Library, page.Id))
        {
            saving = Task.Run(() => store.SaveSnapshot(page.Snapshot()));
            // It waits 750 ms in all between its tries. Meanwhile everything else can use the library.
            var slowest = TimeSpan.Zero;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < 300)
            {
                var before = clock.Elapsed;
                store.GetSetting("anything");
                if (clock.Elapsed - before > slowest) slowest = clock.Elapsed - before;
                await Task.Delay(5);
            }
            Assert.False(saving.IsCompleted);
            Assert.True(slowest < TimeSpan.FromMilliseconds(200), $"The library was held up for {slowest.TotalMilliseconds:0} ms.");
        }
        Assert.True(await saving);
        Assert.Equal("newer", store.LoadPage(page.Id)!.Blocks[0].Text);
    }

    [Fact]
    public void APageThatStaysLockedIsReported()
    {
        using var t = new TempLibrary();
        var page = Sample(t.Library);
        page.Blocks[0].Text = "newer";
        using (new Blocked(t.Library, page.Id))
            Assert.ThrowsAny<Exception>(() => t.Library.Store.SaveSnapshot(page.Snapshot()));
        Assert.Equal("hello", t.Library.Store.LoadPage(page.Id)!.Blocks[0].Text);
        Assert.True(t.Library.Store.SaveSnapshot(page.Snapshot()));
        Assert.Equal("newer", t.Library.Store.LoadPage(page.Id)!.Blocks[0].Text);
    }

    [Fact]
    public async Task ASaveSomethingWaitsForStopsTryingRightAway()
    {
        using var t = new TempLibrary();
        var page = Sample(t.Library);
        using var blocked = new Blocked(t.Library, page.Id);
        using var hurry = new CancellationTokenSource();
        var saving = Task.Run(() => t.Library.Store.SaveSnapshot(page.Snapshot(), hurry.Token));
        await Task.Delay(320); // now in its fourth wait, of 200 ms, or just before it
        var clock = System.Diagnostics.Stopwatch.StartNew();
        hurry.Cancel();
        await Assert.ThrowsAnyAsync<Exception>(() => saving);
        Assert.True(clock.ElapsedMilliseconds < 300, $"It went on for {clock.ElapsedMilliseconds} ms.");
    }

    [Fact]
    public async Task AnotherPcsVersionIsKeptOnceHoweverOftenTheSaveIsTried()
    {
        using var t = new TempLibrary();
        var store = t.Library.Store;
        var page = Sample(t.Library);
        var other = page.Snapshot();
        other.Blocks[0].Text = "from another PC";
        var file = store.GetPath(page.Id)!;
        File.WriteAllBytes(file, PageFile.Serialize(other));
        File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddMinutes(1));
        page.Blocks[0].Text = "mine";

        Task<bool> saving;
        using (new Blocked(t.Library, page.Id))
        {
            saving = Task.Run(() => store.SaveSnapshot(page.Snapshot()));
            await Task.Delay(350);
            Assert.False(saving.IsCompleted);
        }
        Assert.True(await saving);

        Assert.Equal("mine", store.LoadPage(page.Id)!.Blocks[0].Text);
        var kept = Assert.Single(store.GetPages(page.SectionId), p => p.Id != page.Id);
        Assert.Equal("from another PC", store.LoadPage(kept.Id)!.Blocks[0].Text);
    }
}
