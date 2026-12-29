using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using Quill.Core.Export;
using Quill.Core.Model;

namespace Quill.Core.Storage;

/// <summary>
/// All persistence for notebooks, sections, pages and blocks. Notes are plain folders and files
/// (<c>&lt;root&gt;\&lt;Notebook&gt;\&lt;Section&gt;\&lt;Page&gt;.quillnote</c>, plus a hidden <c>.quill.json</c> per folder), and
/// the folder tree is the source of truth (<see cref="Rescan"/> picks up changes made in Explorer). A SQLite database
/// outside the notes folder holds settings, the search index and a header cache; it can be deleted and rebuilt.
/// Thread-safe: every call takes a lock.
/// </summary>
public sealed class NotebookStore : IDisposable
{
    /// <summary>Library format version (2 = folders and page files).</summary>
    public const int SchemaVersion = 2;
    public const string FolderMetaFileName = ".quill.json";
    private const int IndexVersion = 1;

    private readonly object _lock = new();
    private SqliteConnection _db = null!;

    private Dictionary<string, NotebookEntry> _notebooks = new();
    private Dictionary<string, SectionEntry> _sections = new();
    private Dictionary<string, PageEntry> _pages = new();

    private sealed record NotebookEntry(Notebook Model, string Dir);
    private sealed record SectionEntry(Section Model, string Dir);
    private sealed record PageEntry(Page Header, string File);
    private sealed record FolderMeta(string Id, string? Title, uint? Color, int Sort, DateTimeOffset Created);
    private sealed record CachedPage(string Id, string Title, int Sort, DateTimeOffset Created, DateTimeOffset Updated, long MTime, long Size);

    /// <summary>The notes folder.</summary>
    public string RootPath { get; }

    /// <summary>The settings / search index database.</summary>
    public string IndexPath { get; }

    /// <summary>
    /// Deletes a file (<c>isDirectory</c> false) or folder. Defaults to a permanent delete; the app swaps in
    /// "move to Recycle Bin".
    /// </summary>
    public Action<string, bool> Delete { get; set; } = (path, isDirectory) =>
    {
        if (isDirectory) Directory.Delete(path, recursive: true);
        else File.Delete(path);
    };

    /// <summary>
    /// Store a small picture of the page in each file on save, for File Explorer thumbnails (default on).
    /// </summary>
    public bool WritePreviews { get; set; } = true;

    /// <summary>Page files that couldn't be read during the last scan (left untouched on disk).</summary>
    public IReadOnlyList<string> UnreadableFiles { get; private set; } = Array.Empty<string>();

    /// <summary>
    /// Called (inside the store's lock: just hand it to the UI thread) when a save found that the page file had been
    /// changed outside Quill since it was opened, typically by a sync app bringing in an edit from another PC. The
    /// other version is kept as a new page next to it; the arguments are the page's title and the new page's title.
    /// </summary>
    public Action<string, string>? SaveConflict { get; set; }

    // Modified time and size of each page file as of when Quill last read or wrote it, so a save can tell whether
    // something else (a sync app) changed the file in the meantime. Only for pages loaded or saved this session.
    private readonly record struct FileStamp(long Ticks, long Size);
    private readonly Dictionary<string, FileStamp> _known = new();

    private static FileStamp? StampOf(string file)
    {
        try
        {
            var fi = new FileInfo(file);
            return fi.Exists ? new FileStamp(fi.LastWriteTimeUtc.Ticks, fi.Length) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    public NotebookStore(string rootPath, string indexPath)
    {
        RootPath = Path.GetFullPath(rootPath);
        IndexPath = Path.GetFullPath(indexPath);
        Directory.CreateDirectory(RootPath);
        OpenIndex();
        Rescan();
    }

    public void Dispose()
    {
        lock (_lock)
        {
            try { Exec("PRAGMA wal_checkpoint(TRUNCATE);"); } catch { /* closing anyway */ }
            _db.Dispose();
        }
    }

    // ================================================================ index database

    private void OpenIndex()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(IndexPath)!);
        try
        {
            OpenIndexCore();
        }
        catch (SqliteException)
        {
            // A corrupt cache is never worth failing over: it only holds things we can rebuild (and settings).
            try { _db?.Dispose(); } catch { }
            foreach (var suffix in new[] { "", "-wal", "-shm" })
                try { File.Delete(IndexPath + suffix); } catch (IOException) { }
            OpenIndexCore();
        }
    }

    private void OpenIndexCore()
    {
        _db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = IndexPath, Pooling = false }.ToString());
        _db.Open();
        Exec("PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL;");
        var version = Convert.ToInt32(Scalar("PRAGMA user_version;"), CultureInfo.InvariantCulture);
        if (version < IndexVersion)
        {
            Exec("""
                CREATE TABLE IF NOT EXISTS settings(key TEXT PRIMARY KEY, value TEXT NOT NULL);
                CREATE TABLE IF NOT EXISTS page_cache(
                    path TEXT PRIMARY KEY, id TEXT NOT NULL, title TEXT NOT NULL, sort INTEGER NOT NULL,
                    created TEXT NOT NULL, updated TEXT NOT NULL, mtime INTEGER NOT NULL, size INTEGER NOT NULL);
                CREATE VIRTUAL TABLE IF NOT EXISTS page_fts USING fts5(page_id UNINDEXED, title, body, tokenize='unicode61 remove_diacritics 2');
                PRAGMA user_version = 1;
                """);
        }
    }

    // ================================================================ scanning

    /// <summary>
    /// Re-reads the folder tree (picking up changes made in File Explorer) and refreshes the search index for any
    /// page file that changed. Returns true if notebooks, sections or pages were added, removed, renamed or moved.
    /// </summary>
    public bool Rescan()
    {
        lock (_lock)
        {
            var before = Signature();
            ScanLocked();
            return before != Signature();
        }
    }

    private void ScanLocked()
    {
        var notebooks = new Dictionary<string, NotebookEntry>();
        var sections = new Dictionary<string, SectionEntry>();
        var pages = new Dictionary<string, PageEntry>();
        var unreadable = new List<string>();
        var setAside = new List<string>();
        var cache = LoadCache();
        var seenPaths = new HashSet<string>(StringComparer.Ordinal);

        using var tx = _db.BeginTransaction();
        foreach (var nbDir in VisibleDirectories(RootPath))
        {
            var meta = EnsureFolderMeta(nbDir, notebooks.Keys, notebooks.Values.Select(n => n.Model.SortOrder));
            var nb = new Notebook
            {
                Id = meta.Id,
                Title = TitleFor(meta.Title ?? Path.GetFileName(nbDir), Path.GetFileName(nbDir), "Untitled notebook"),
                Color = meta.Color ?? new Notebook().Color,
                SortOrder = meta.Sort,
                CreatedAt = meta.Created,
                UpdatedAt = Directory.GetLastWriteTimeUtc(nbDir),
            };
            notebooks[nb.Id] = new NotebookEntry(nb, nbDir);

            foreach (var secDir in VisibleDirectories(nbDir))
            {
                var smeta = EnsureFolderMeta(secDir, sections.Keys,
                    sections.Values.Where(s => s.Model.NotebookId == nb.Id).Select(s => s.Model.SortOrder));
                var sec = new Section
                {
                    Id = smeta.Id,
                    NotebookId = nb.Id,
                    Title = TitleFor(smeta.Title ?? Path.GetFileName(secDir), Path.GetFileName(secDir), "Untitled section"),
                    SortOrder = smeta.Sort,
                    CreatedAt = smeta.Created,
                    UpdatedAt = Directory.GetLastWriteTimeUtc(secDir),
                };
                sections[sec.Id] = new SectionEntry(sec, secDir);

                MigrateLegacyPages(secDir);
                setAside.AddRange(Directory.EnumerateFiles(secDir, "*" + PageFile.Extension + SetAsideSuffix));
                // Files Quill already knew go first, so when a sync app or Explorer makes a copy ("Page (1)") the
                // original keeps its identity and the copy is the one that gets a new id.
                foreach (var file in Directory.EnumerateFiles(secDir, "*" + PageFile.Extension).OrderBy(f => cache.ContainsKey(f) ? 0 : 1))
                {
                    if (!file.EndsWith(PageFile.Extension, StringComparison.OrdinalIgnoreCase)) continue; // "*.ext" also matches "*.extx" on Windows
                    seenPaths.Add(file);
                    var fi = new FileInfo(file);
                    Page header;
                    if (cache.TryGetValue(file, out var c) && c.MTime == fi.LastWriteTimeUtc.Ticks && c.Size == fi.Length && !pages.ContainsKey(c.Id))
                    {
                        header = new Page { Id = c.Id, Title = c.Title, SortOrder = c.Sort, CreatedAt = c.Created, UpdatedAt = c.Updated };
                    }
                    else
                    {
                        Page full;
                        try { full = PageFile.Deserialize(File.ReadAllBytes(file)); }
                        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
                        {
                            unreadable.Add(file);
                            continue;
                        }
                        if (pages.ContainsKey(full.Id))
                        {
                            // A copy made in Explorer: give it its own identity.
                            full.Id = Notebook.NewId();
                            foreach (var b in full.Blocks) b.Id = Notebook.NewId();
                            WriteAtomic(file, PageFile.Serialize(full));
                            fi.Refresh();
                        }
                        full.Title = TitleFor(full.Title, Path.GetFileNameWithoutExtension(file), "Untitled page");
                        header = HeaderOf(full);
                        UpsertCache(file, header, fi);
                        UpsertFts(full);
                    }
                    header.SectionId = sec.Id;
                    header.Title = TitleFor(header.Title, Path.GetFileNameWithoutExtension(file), "Untitled page");
                    pages[header.Id] = new PageEntry(header, file);
                }
            }
        }

        foreach (var stale in cache.Keys.Where(p => !seenPaths.Contains(p)))
            Exec("DELETE FROM page_cache WHERE path=$p", ("$p", stale));
        using (var cmd = Cmd("SELECT page_id FROM page_fts"))
        using (var r = cmd.ExecuteReader())
        {
            var gone = new List<string>();
            while (r.Read()) if (!pages.ContainsKey(r.GetString(0))) gone.Add(r.GetString(0));
            r.Close();
            foreach (var id in gone) Exec("DELETE FROM page_fts WHERE page_id=$id", ("$id", id));
        }
        tx.Commit();

        _notebooks = notebooks;
        _sections = sections;
        _pages = pages;
        UnreadableFiles = unreadable;

        if (RecoverSetAside(setAside, pages.Keys)) ScanLocked();
    }

    private const string SetAsideSuffix = ".old";

    /// <summary>
    /// Older versions renamed a page by setting its file aside as "….quillnote.old" first, so closing Quill at the wrong
    /// moment left only that file, which nothing showed. Puts such pages back. Returns true if there were any.
    /// </summary>
    private static bool RecoverSetAside(List<string> files, IEnumerable<string> shownIds)
    {
        var shown = shownIds.ToHashSet();
        var found = false;
        foreach (var aside in files)
        {
            var file = aside[..^SetAsideSuffix.Length];
            try
            {
                if (File.Exists(file) || !shown.Add(PageFile.Deserialize(File.ReadAllBytes(aside), headerOnly: true).Id)) continue;
                File.Move(aside, file);
                found = true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { /* leave it */ }
        }
        return found;
    }

    private string Signature()
    {
        var sb = new StringBuilder();
        foreach (var n in _notebooks.Values.OrderBy(n => n.Model.Id, StringComparer.Ordinal))
            sb.Append("n|").Append(n.Model.Id).Append('|').Append(n.Model.Title).Append('|').Append(n.Model.SortOrder).Append('|').Append(n.Model.Color).Append('\n');
        foreach (var s in _sections.Values.OrderBy(s => s.Model.Id, StringComparer.Ordinal))
            sb.Append("s|").Append(s.Model.Id).Append('|').Append(s.Model.NotebookId).Append('|').Append(s.Model.Title).Append('|').Append(s.Model.SortOrder).Append('\n');
        foreach (var p in _pages.Values.OrderBy(p => p.Header.Id, StringComparer.Ordinal))
            sb.Append("p|").Append(p.Header.Id).Append('|').Append(p.Header.SectionId).Append('|').Append(p.Header.Title).Append('|').Append(p.Header.SortOrder).Append('\n');
        return sb.ToString();
    }

    private static IEnumerable<string> VisibleDirectories(string parent)
    {
        IEnumerable<string> dirs;
        try { dirs = Directory.EnumerateDirectories(parent).ToList(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { yield break; }
        foreach (var d in dirs)
        {
            var name = Path.GetFileName(d);
            if (name.StartsWith('.') || name.StartsWith('$')) continue;
            FileAttributes attrs;
            try { attrs = File.GetAttributes(d); } catch (IOException) { continue; }
            if ((attrs & (FileAttributes.Hidden | FileAttributes.System)) != 0) continue;
            yield return d;
        }
    }

    private Dictionary<string, CachedPage> LoadCache()
    {
        var map = new Dictionary<string, CachedPage>(StringComparer.Ordinal);
        using var cmd = Cmd("SELECT path,id,title,sort,created,updated,mtime,size FROM page_cache");
        using var r = cmd.ExecuteReader();
        while (r.Read())
            map[r.GetString(0)] = new CachedPage(r.GetString(1), r.GetString(2), r.GetInt32(3), D(r.GetString(4)), D(r.GetString(5)), r.GetInt64(6), r.GetInt64(7));
        return map;
    }

    private void UpsertCache(string path, Page header, FileInfo fi)
    {
        Exec("""
            INSERT INTO page_cache(path,id,title,sort,created,updated,mtime,size) VALUES($p,$id,$t,$s,$c,$u,$m,$z)
            ON CONFLICT(path) DO UPDATE SET id=$id,title=$t,sort=$s,created=$c,updated=$u,mtime=$m,size=$z
            """,
            ("$p", path), ("$id", header.Id), ("$t", header.Title), ("$s", header.SortOrder),
            ("$c", S(header.CreatedAt)), ("$u", S(header.UpdatedAt)), ("$m", fi.LastWriteTimeUtc.Ticks), ("$z", fi.Length));
    }

    private void UpsertFts(Page page)
    {
        Exec("DELETE FROM page_fts WHERE page_id=$id", ("$id", page.Id));
        Exec("INSERT INTO page_fts(page_id,title,body) VALUES($id,$t,$b)", ("$id", page.Id), ("$t", page.Title), ("$b", PageFile.BodyText(page)));
    }

    // ================================================================ folder metadata

    private FolderMeta EnsureFolderMeta(string dir, IEnumerable<string> takenIds, IEnumerable<int> siblingSorts)
    {
        var meta = ReadFolderMeta(dir);
        if (meta is null || takenIds.Contains(meta.Id))
        {
            // New folder made in Explorer (or a copied one): give it an identity and put it last.
            meta = new FolderMeta(Notebook.NewId(), meta?.Title, meta?.Color, siblingSorts.DefaultIfEmpty(-1).Max() + 1,
                meta?.Created ?? new DateTimeOffset(Directory.GetCreationTimeUtc(dir), TimeSpan.Zero));
            TryWriteFolderMeta(dir, meta);
        }
        return meta;
    }

    private static FolderMeta? ReadFolderMeta(string dir)
    {
        var file = Path.Combine(dir, FolderMetaFileName);
        if (!File.Exists(file)) return null;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllBytes(file));
            var r = doc.RootElement;
            var id = r.TryGetProperty("id", out var i) && i.ValueKind == JsonValueKind.String ? i.GetString() : null;
            if (string.IsNullOrWhiteSpace(id)) return null;
            return new FolderMeta(
                id,
                r.TryGetProperty("title", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null,
                r.TryGetProperty("color", out var c) && c.ValueKind == JsonValueKind.Number && c.TryGetUInt32(out var cv) ? cv : null,
                r.TryGetProperty("sort", out var s) && s.ValueKind == JsonValueKind.Number && s.TryGetInt32(out var sv) ? sv : 0,
                r.TryGetProperty("created", out var cr) && cr.ValueKind == JsonValueKind.String && DateTimeOffset.TryParse(cr.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var crv)
                    ? crv : DateTimeOffset.UtcNow);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return null;
        }
    }

    private static void TryWriteFolderMeta(string dir, FolderMeta meta)
    {
        try { WriteFolderMeta(dir, meta); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* read-only folder: identity just won't persist */ }
    }

    private static void WriteFolderMeta(string dir, FolderMeta meta)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["id"] = meta.Id,
            ["title"] = meta.Title,
            ["color"] = meta.Color,
            ["sort"] = meta.Sort,
            ["created"] = S(meta.Created),
        });
        WriteHidden(Path.Combine(dir, FolderMetaFileName), Encoding.UTF8.GetBytes(json));
    }

    /// <summary>Writes a file and marks it hidden. (Windows refuses to overwrite a hidden file with FileMode.Create.)</summary>
    internal static void WriteHidden(string path, byte[] data)
    {
        using (var fs = new FileStream(path, FileMode.OpenOrCreate, FileAccess.Write, FileShare.None))
        {
            fs.SetLength(0);
            fs.Write(data);
            fs.Flush(flushToDisk: true);
        }
        if (OperatingSystem.IsWindows())
            try { File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.Hidden); } catch (IOException) { }
    }

    // ================================================================ notebooks

    public List<Notebook> GetNotebooks()
    {
        lock (_lock)
            return _notebooks.Values.Select(e => Copy(e.Model))
                .OrderBy(n => n.SortOrder).ThenBy(n => n.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public Notebook? GetNotebook(string id)
    {
        lock (_lock) return _notebooks.TryGetValue(id, out var e) ? Copy(e.Model) : null;
    }

    public Notebook CreateNotebook(string title)
    {
        int sort;
        lock (_lock) sort = _notebooks.Values.Select(n => n.Model.SortOrder).DefaultIfEmpty(-1).Max() + 1;
        var nb = new Notebook { Title = title, SortOrder = sort };
        SaveNotebook(nb);
        return nb;
    }

    /// <summary>Creates or updates a notebook. A new title renames its folder.</summary>
    public void SaveNotebook(Notebook nb)
    {
        lock (_lock)
        {
            nb.UpdatedAt = DateTimeOffset.UtcNow;
            string dir;
            if (_notebooks.TryGetValue(nb.Id, out var existing))
                dir = RenameFolderIfNeeded(existing.Dir, RootPath, nb.Title, "Untitled notebook");
            else
            {
                dir = UniquePath(RootPath, SafeName(nb.Title, "Untitled notebook"), "", null);
                Directory.CreateDirectory(dir);
            }
            WriteFolderMeta(dir, new FolderMeta(nb.Id, nb.Title, nb.Color, nb.SortOrder, nb.CreatedAt));
            ScanLocked();
        }
    }

    public void DeleteNotebook(string id)
    {
        lock (_lock)
        {
            if (!_notebooks.TryGetValue(id, out var e)) return;
            Delete(e.Dir, true);
            ScanLocked();
        }
    }

    // ================================================================ sections

    public List<Section> GetSections(string notebookId)
    {
        lock (_lock)
            return _sections.Values.Where(s => s.Model.NotebookId == notebookId).Select(s => Copy(s.Model))
                .OrderBy(s => s.SortOrder).ThenBy(s => s.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public Section? GetSection(string id)
    {
        lock (_lock) return _sections.TryGetValue(id, out var e) ? Copy(e.Model) : null;
    }

    public Section CreateSection(string notebookId, string title)
    {
        int sort;
        lock (_lock) sort = _sections.Values.Where(s => s.Model.NotebookId == notebookId).Select(s => s.Model.SortOrder).DefaultIfEmpty(-1).Max() + 1;
        var s = new Section { NotebookId = notebookId, Title = title, SortOrder = sort };
        SaveSection(s);
        return s;
    }

    /// <summary>Creates or updates a section. A new title renames its folder; a new notebook moves it.</summary>
    public void SaveSection(Section s)
    {
        lock (_lock)
        {
            if (!_notebooks.TryGetValue(s.NotebookId, out var nb))
                throw new InvalidOperationException("That notebook no longer exists.");
            s.UpdatedAt = DateTimeOffset.UtcNow;
            string dir;
            if (_sections.TryGetValue(s.Id, out var existing))
                dir = RenameFolderIfNeeded(existing.Dir, nb.Dir, s.Title, "Untitled section");
            else
            {
                dir = UniquePath(nb.Dir, SafeName(s.Title, "Untitled section"), "", null);
                Directory.CreateDirectory(dir);
            }
            WriteFolderMeta(dir, new FolderMeta(s.Id, s.Title, null, s.SortOrder, s.CreatedAt));
            ScanLocked();
        }
    }

    public void DeleteSection(string id)
    {
        lock (_lock)
        {
            if (!_sections.TryGetValue(id, out var e)) return;
            Delete(e.Dir, true);
            ScanLocked();
        }
    }

    /// <summary>Moves/renames a folder so it lives in <paramref name="parent"/> and is named after <paramref name="title"/>.</summary>
    private string RenameFolderIfNeeded(string dir, string parent, string title, string fallback)
    {
        var sameParent = string.Equals(Path.GetDirectoryName(dir), parent, StringComparison.OrdinalIgnoreCase);
        if (sameParent && TitleMatchesName(title, Path.GetFileName(dir), fallback)) return dir;
        var target = UniquePath(parent, SafeName(title, fallback), "", dir);
        if (string.Equals(target, dir, StringComparison.Ordinal)) return dir;
        if (string.Equals(target, dir, StringComparison.OrdinalIgnoreCase))
        {
            // Case-only rename: go through a temporary name.
            var tmp = dir + ".renaming-" + Guid.NewGuid().ToString("N")[..6];
            Directory.Move(dir, tmp);
            Directory.Move(tmp, target);
        }
        else Directory.Move(dir, target);
        Exec("UPDATE page_cache SET path = $new || substr(path, $len + 1) WHERE substr(path, 1, $len) = $old",
            ("$new", target), ("$old", dir), ("$len", dir.Length));
        return target;
    }

    // ================================================================ pages

    /// <summary>Page headers only (no blocks), for the navigation tree.</summary>
    public List<Page> GetPages(string sectionId)
    {
        lock (_lock)
            return _pages.Values.Where(p => p.Header.SectionId == sectionId).Select(p => Copy(p.Header))
                .OrderBy(p => p.SortOrder).ThenBy(p => p.CreatedAt).ToList();
    }

    /// <summary>Header (no blocks) of one page, or null.</summary>
    public Page? GetPageHeader(string id)
    {
        lock (_lock) return _pages.TryGetValue(id, out var e) ? Copy(e.Header) : null;
    }

    /// <summary>Full page including blocks and annotations.</summary>
    public Page? LoadPage(string id)
    {
        lock (_lock)
        {
            if (!_pages.TryGetValue(id, out var e)) return null;
            Page page;
            var stamp = StampOf(e.File);
            try { page = PageFile.Deserialize(File.ReadAllBytes(e.File)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { return null; }
            if (stamp is { } st) _known[id] = st;
            page.Id = id;
            page.SectionId = e.Header.SectionId;
            page.Title = e.Header.Title;
            foreach (var b in page.Blocks) b.PageId = id;
            return page;
        }
    }

    public Page CreatePage(string sectionId, string title = "")
    {
        int sort;
        lock (_lock) sort = _pages.Values.Where(p => p.Header.SectionId == sectionId).Select(p => p.Header.SortOrder).DefaultIfEmpty(-1).Max() + 1;
        var p = new Page { SectionId = sectionId, Title = title, SortOrder = sort };
        p.Blocks.Add(new Block { PageId = p.Id, Type = BlockType.Paragraph });
        SavePage(p);
        return p;
    }

    /// <summary>
    /// Writes the page file (atomically), renaming or moving it if the title or section changed, and updates the
    /// search index.
    /// </summary>
    public void SavePage(Page page) => SavePage(page, touch: true);

    /// <param name="touch">Set the page's modified time to now (false keeps it, e.g. when importing).</param>
    public void SavePage(Page page, bool touch) => SavePage(page, touch, preview: true);

    /// <param name="touch">Set the page's modified time to now (false keeps it, e.g. when importing).</param>
    /// <param name="preview">
    /// Draw a fresh Explorer preview picture now. The editor passes false for its frequent saves while you write, so a
    /// save never stops the pen to draw a thumbnail; it keeps the last picture and calls <see cref="RefreshPreview"/>
    /// in the background once you pause.
    /// </param>
    public void SavePage(Page page, bool touch, bool preview)
    {
        lock (_lock)
        {
            PrepareSave(page, touch, preview);
            CommitSave(page, PageFile.Serialize(page), SwapAttempts);
            if (WritePreviews && preview) PreviewChanged?.Invoke(page.Id);
        }
    }

    /// <summary>
    /// Saves a page from a background thread, so the editor never waits for the disk or for a sync app that has the file
    /// locked: the slow parts, turning the page into a file and waiting to try again, happen outside the store's lock.
    /// </summary>
    /// <param name="copy">A <see cref="Page.Snapshot"/> nothing else touches. Gets the new modified time and the latest preview picture.</param>
    /// <param name="hurry">Cancelled when something waits for this save: it then tries at most once more, without waiting.</param>
    /// <returns>False, with nothing written, if the page isn't in the library any more: saving it would bring it back.</returns>
    public bool SaveSnapshot(Page copy, CancellationToken hurry = default)
    {
        lock (_lock)
        {
            if (!_pages.ContainsKey(copy.Id)) return false;
            PrepareSave(copy, touch: true, preview: false);
        }
        var data = PageFile.Serialize(copy);
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                lock (_lock)
                {
                    if (!_pages.ContainsKey(copy.Id)) return false;
                    CommitSave(copy, data, swapAttempts: 1);
                    return true;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                       && attempt < SwapAttempts && !hurry.IsCancellationRequested) { }
            hurry.WaitHandle.WaitOne(50 * attempt);
        }
    }

    /// <summary>Brings the page's times, block order and preview picture up to date before it's turned into a file.</summary>
    private void PrepareSave(Page page, bool touch, bool preview)
    {
        if (!_sections.ContainsKey(page.SectionId))
            throw new InvalidOperationException("That section no longer exists.");
        if (touch) page.UpdatedAt = DateTimeOffset.UtcNow;
        for (int i = 0; i < page.Blocks.Count; i++)
        {
            page.Blocks[i].PageId = page.Id;
            page.Blocks[i].SortOrder = i;
        }

        if (WritePreviews && preview)
        {
            page.Preview = RenderPreview(page) ?? page.Preview;
            _freshPreviews.Remove(page.Id);
            _stalePreviews.Remove(page.Id);
        }
        else
        {
            // A picture drawn in the background since this page object was loaded is newer than the one it holds.
            if (_freshPreviews.Remove(page.Id, out var fresh)) page.Preview = fresh;
            if (WritePreviews) _stalePreviews.Add(page.Id);
        }
    }

    // Another PC's version of these pages was kept as a page of its own (its title), but the page itself couldn't be saved
    // yet. Saving it again mustn't keep that version twice, and says so once it works. Guarded by _lock.
    private readonly Dictionary<string, string> _keptVersions = new();

    /// <summary>Writes a prepared page to its file and updates the index.</summary>
    private void CommitSave(Page page, byte[] data, int swapAttempts)
    {
        if (!_sections.TryGetValue(page.SectionId, out var sec))
            throw new InvalidOperationException("That section no longer exists.");
        _pages.TryGetValue(page.Id, out var existing);
        var oldFile = existing?.File;
        string file;
        if (oldFile is not null && string.Equals(Path.GetDirectoryName(oldFile), sec.Dir, StringComparison.OrdinalIgnoreCase)
            && TitleMatchesName(page.Title, Path.GetFileNameWithoutExtension(oldFile), "Untitled page"))
            file = oldFile;
        else
            file = UniquePath(sec.Dir, SafeName(page.Title, "Untitled page"), PageFile.Extension, oldFile);

        // Changed outside Quill since we last read or wrote it (a sync app brought in an edit made on another PC)?
        // Keep that version as its own page rather than writing over it.
        if (oldFile is not null && _known.TryGetValue(page.Id, out var known) && StampOf(oldFile) is { } now && now != known)
        {
            _keptVersions[page.Id] = KeepOtherVersion(oldFile, page.Title);
            _known[page.Id] = now;
        }

        if (oldFile is not null && !string.Equals(oldFile, file, StringComparison.Ordinal) && File.Exists(oldFile))
        {
            // Rename/move the file, then write to it. The page is in one file or the other at every moment, so
            // Quill being closed in between (a crash, the power going) can't make it disappear.
            File.Move(oldFile, file);
            try { WriteAtomic(file, data, swapAttempts); }
            catch { File.Move(file, oldFile); throw; }
            Exec("DELETE FROM page_cache WHERE path=$p", ("$p", oldFile));
        }
        else WriteAtomic(file, data, swapAttempts);

        var header = HeaderOf(page);
        header.Title = TitleFor(page.Title, Path.GetFileNameWithoutExtension(file), "Untitled page");
        using var tx = _db.BeginTransaction();
        UpsertCache(file, header, new FileInfo(file));
        UpsertFts(page);
        tx.Commit();
        _pages[page.Id] = new PageEntry(header, file);
        if (StampOf(file) is { } saved) _known[page.Id] = saved;
        if (_keptVersions.Remove(page.Id, out var kept))
        {
            ScanLocked(); // list the kept copy right away
            SaveConflict?.Invoke(header.Title, kept);
        }
    }

    /// <summary>
    /// Copies the page file as it is on disk now into a new page beside it (with its own ids, so both show up), named
    /// "Title (other version)". Returns the new page's title.
    /// </summary>
    private string KeepOtherVersion(string file, string title)
    {
        var dir = Path.GetDirectoryName(file)!;
        var baseTitle = (string.IsNullOrWhiteSpace(title) ? "Untitled page" : title.Trim()) + " (other version)";
        var target = UniquePath(dir, SafeName(baseTitle, "Untitled page"), PageFile.Extension, null);
        var bytes = File.ReadAllBytes(file);
        try
        {
            var other = PageFile.Deserialize(bytes);
            other.Id = Notebook.NewId();
            foreach (var b in other.Blocks) b.Id = Notebook.NewId();
            other.Title = Path.GetFileNameWithoutExtension(target);
            bytes = PageFile.Serialize(other);
        }
        catch (InvalidDataException) { /* not readable as a page: keep the bytes as they are */ }
        WriteAtomic(target, bytes);
        return Path.GetFileNameWithoutExtension(target);
    }

    /// <summary>
    /// For a page that can't be saved (its file is locked, or its folder is gone) and is about to be closed: writes it as
    /// a new page, "Title (unsaved changes)", beside the original, or into <paramref name="fallbackFolder"/> if that
    /// fails too. Returns the file it wrote.
    /// </summary>
    public string KeepUnsaved(Page page, string fallbackFolder)
    {
        lock (_lock)
        {
            var copy = PageFile.Deserialize(PageFile.Serialize(page));
            copy.Id = Notebook.NewId();
            foreach (var b in copy.Blocks) b.Id = Notebook.NewId();
            var title = (string.IsNullOrWhiteSpace(page.Title) ? "Untitled page" : page.Title.Trim()) + " (unsaved changes)";
            string Write(string dir)
            {
                var file = UniquePath(dir, SafeName(title, "Untitled page"), PageFile.Extension, null);
                copy.Title = Path.GetFileNameWithoutExtension(file);
                WriteAtomic(file, PageFile.Serialize(copy));
                return file;
            }
            if (_sections.TryGetValue(page.SectionId, out var sec) && Directory.Exists(sec.Dir))
                try
                {
                    var kept = Write(sec.Dir);
                    ScanLocked(); // list it right away
                    return kept;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* try the other folder */ }
            Directory.CreateDirectory(fallbackFolder);
            return Write(fallbackFolder);
        }
    }

    /// <summary>
    /// True if the page's file was changed outside Quill (e.g. by a sync app) since Quill last read or wrote it. The
    /// app reloads an open page with no unsaved edits when this is true.
    /// </summary>
    public bool ChangedOnDisk(string pageId)
    {
        lock (_lock)
            return _pages.TryGetValue(pageId, out var e) && _known.TryGetValue(pageId, out var known)
                && StampOf(e.File) is { } now && now != known;
    }

    /// <summary>True if the page's file is only in the cloud (OneDrive, Google Drive, Dropbox "online-only") right now.</summary>
    public bool IsOnlineOnly(string pageId)
    {
        string file;
        lock (_lock)
        {
            if (!_pages.TryGetValue(pageId, out var e)) return false;
            file = e.File;
        }
        return IsOnlineOnlyFile(file);
    }

    /// <summary>True if the file is a cloud placeholder whose contents aren't on this PC.</summary>
    public static bool IsOnlineOnlyFile(string file)
    {
        try { return File.Exists(file) && IsCloudOnly(File.GetAttributes(file)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    private string AttachmentsPath => Path.Combine(RootPath, Library.HiddenFolderName, Library.AttachmentsFolderName);

    /// <summary>PNG preview of a page, or null if it couldn't be drawn (a preview must never stop a save).</summary>
    private byte[]? RenderPreview(Page page)
    {
        try { return PagePreview.Render(page, rel => Library.ResolveAttachment(AttachmentsPath, rel)); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            PreviewError?.Invoke(ex);
            return null;
        }
    }

    // Pages saved without a fresh preview picture, and pictures drawn in the background that the editor's page object
    // hasn't picked up yet. Both guarded by _lock.
    private readonly HashSet<string> _stalePreviews = new();
    private readonly Dictionary<string, byte[]> _freshPreviews = new();

    /// <summary>Pages saved since their preview picture was last drawn.</summary>
    public IReadOnlyList<string> StalePreviews()
    {
        lock (_lock) return _stalePreviews.ToList();
    }

    /// <summary>
    /// Draws a fresh preview picture for a page saved with <c>preview: false</c> and writes it into the file, keeping the
    /// file's modified time. Safe to run in the background: the drawing happens outside the lock, and nothing is written
    /// if the page was saved again in the meantime (that save stays stale and the next refresh catches up).
    /// </summary>
    /// <returns>True if a new picture was written.</returns>
    public bool RefreshPreview(string pageId)
    {
        string file;
        byte[] bytes;
        lock (_lock)
        {
            if (!WritePreviews || !_stalePreviews.Contains(pageId) || !_pages.TryGetValue(pageId, out var entry)) return false;
            file = entry.File;
            try { bytes = File.ReadAllBytes(file); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
        }
        Page page;
        try { page = PageFile.Deserialize(bytes); }
        catch (InvalidDataException) { return false; }
        var preview = RenderPreview(page);
        if (preview is null) return false;
        page.Preview = preview;
        var data = PageFile.Serialize(page);
        lock (_lock)
        {
            if (!_pages.TryGetValue(pageId, out var e) || !string.Equals(e.File, file, StringComparison.Ordinal)) return false;
            try
            {
                var fi = new FileInfo(file);
                if (!fi.Exists || fi.Length != bytes.Length || !File.ReadAllBytes(file).AsSpan().SequenceEqual(bytes)) return false;
                var mtime = fi.LastWriteTimeUtc;
                WriteAtomic(file, data);
                File.SetLastWriteTimeUtc(file, mtime);
                UpsertCache(file, e.Header, new FileInfo(file));
                if (_known.ContainsKey(pageId) && StampOf(file) is { } st) _known[pageId] = st;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
            _stalePreviews.Remove(pageId);
            _freshPreviews[pageId] = preview;
        }
        PreviewChanged?.Invoke(pageId);
        return true;
    }

    /// <summary>
    /// The page's preview picture (PNG) for showing in the app: the one stored in its file, or a freshly drawn one if the
    /// file has none yet. Null if the page is gone, can't be drawn, or is only in the cloud (reading it would download
    /// it). Safe to call in the background.
    /// </summary>
    public byte[]? GetPreview(string pageId)
    {
        string file;
        lock (_lock)
        {
            if (!_pages.TryGetValue(pageId, out var entry)) return null;
            file = entry.File;
        }
        try
        {
            if (!File.Exists(file) || IsCloudOnly(File.GetAttributes(file))) return null;
            // Shared for delete too, so a save that swaps the file in meanwhile isn't blocked.
            using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                if (PageFile.ReadPreview(stream) is { } stored) return stored;
            return RenderPreview(PageFile.Deserialize(File.ReadAllBytes(file)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { return null; }
    }

    /// <summary>
    /// A new preview picture was written for this page (its id). Raised on whichever thread wrote it, so handlers must
    /// return quickly and not call back into the store.
    /// </summary>
    public event Action<string>? PreviewChanged;

    /// <summary>Called when a page preview couldn't be drawn (for logging).</summary>
    public Action<Exception>? PreviewError { get; set; }

    /// <summary>
    /// Adds a preview picture to page files saved before previews existed, so they get a File Explorer thumbnail.
    /// Keeps each file's modified time. Skips files that are open elsewhere or only in the cloud (OneDrive
    /// "online-only" files would otherwise be downloaded). Safe to run in the background.
    /// </summary>
    /// <returns>Number of files updated.</returns>
    public int AddMissingPreviews(CancellationToken cancel = default)
    {
        List<(string Id, string File)> todo;
        lock (_lock) todo = _pages.Values.Select(e => (e.Header.Id, e.File)).ToList();
        int updated = 0;
        foreach (var (id, file) in todo)
        {
            if (cancel.IsCancellationRequested) break;
            try
            {
                var fi = new FileInfo(file);
                if (!fi.Exists || IsCloudOnly(fi.Attributes)) continue;
                var bytes = File.ReadAllBytes(file);
                if (PageFile.HasPreview(bytes)) continue;
                var page = PageFile.Deserialize(bytes);
                // Draw outside the lock so saves from the editor never wait on it.
                var preview = RenderPreview(page);
                if (preview is null) continue;
                page.Preview = preview;
                var data = PageFile.Serialize(page);
                lock (_lock)
                {
                    // Only write if nothing touched the file in the meantime.
                    if (!_pages.TryGetValue(id, out var e) || !string.Equals(e.File, file, StringComparison.Ordinal)) continue;
                    fi.Refresh();
                    if (!fi.Exists || fi.Length != bytes.Length || !File.ReadAllBytes(file).AsSpan().SequenceEqual(bytes)) continue;
                    var known = _known.TryGetValue(id, out var k) && StampOf(file) == k;
                    var mtime = fi.LastWriteTimeUtc;
                    WriteAtomic(file, data);
                    File.SetLastWriteTimeUtc(file, mtime);
                    UpsertCache(file, e.Header, new FileInfo(file));
                    if (known && StampOf(file) is { } st) _known[id] = st;
                    updated++;
                }
                PreviewChanged?.Invoke(id);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                // Locked, read-only or not a page: leave it alone.
            }
        }
        return updated;
    }

    private static bool IsCloudOnly(FileAttributes a) =>
        (a & FileAttributes.Offline) != 0 || ((int)a & 0x00400000 /* RECALL_ON_DATA_ACCESS */) != 0 || ((int)a & 0x00040000 /* RECALL_ON_OPEN */) != 0;

    /// <summary>Updates only title/section/sort (used by rename, move and reorder).</summary>
    public void SavePageHeader(Page page)
    {
        lock (_lock)
        {
            var full = LoadPage(page.Id);
            if (full is null) return;
            full.Title = page.Title;
            full.SectionId = page.SectionId;
            full.SortOrder = page.SortOrder;
            SavePage(full);
            page.UpdatedAt = full.UpdatedAt;
        }
    }

    public void DeletePage(string id)
    {
        lock (_lock)
        {
            if (!_pages.TryGetValue(id, out var e)) return;
            if (File.Exists(e.File)) Delete(e.File, false);
            _known.Remove(id);
            Exec("DELETE FROM page_fts WHERE page_id=$id", ("$id", id));
            Exec("DELETE FROM page_cache WHERE path=$p", ("$p", e.File));
            _pages.Remove(id);
        }
    }

    // ================================================================ paths

    /// <summary>Folder of a notebook or section, or the file of a page. Null if the id is unknown.</summary>
    public string? GetPath(string id)
    {
        lock (_lock)
        {
            if (_pages.TryGetValue(id, out var p)) return p.File;
            if (_sections.TryGetValue(id, out var s)) return s.Dir;
            if (_notebooks.TryGetValue(id, out var n)) return n.Dir;
            return null;
        }
    }

    /// <summary>Id of the notebook, section or page stored at <paramref name="path"/>, or null.</summary>
    public string? FindByPath(string path)
    {
        var full = Path.GetFullPath(path);
        lock (_lock)
        {
            foreach (var p in _pages.Values) if (string.Equals(p.File, full, StringComparison.OrdinalIgnoreCase)) return p.Header.Id;
            foreach (var s in _sections.Values) if (string.Equals(s.Dir, full, StringComparison.OrdinalIgnoreCase)) return s.Model.Id;
            foreach (var n in _notebooks.Values) if (string.Equals(n.Dir, full, StringComparison.OrdinalIgnoreCase)) return n.Model.Id;
            return null;
        }
    }

    /// <summary>Turns a title into a safe file or folder name (Windows rules, so a library can move between machines).</summary>
    public static string SafeName(string? title, string fallback)
    {
        var s = (title ?? "").Trim();
        var sb = new StringBuilder(s.Length);
        foreach (var ch in s)
            sb.Append(ch < 32 || "<>:\"/\\|?*".Contains(ch) ? '-' : ch);
        var name = sb.ToString().Trim().TrimEnd('.', ' ');
        while (name.StartsWith('.')) name = name[1..];
        if (name.Length > 80) name = name[..80].TrimEnd('.', ' ');
        if (name.Length == 0) name = fallback;
        if (Regex.IsMatch(name, @"^(CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9])(\..*)?$", RegexOptions.IgnoreCase)) name = "_" + name;
        return name;
    }

    /// <summary>True if a file named <paramref name="name"/> could have been created for <paramref name="title"/> (incl. "Title (2)").</summary>
    private static bool TitleMatchesName(string? title, string name, string fallback)
    {
        var safe = SafeName(title, fallback);
        if (string.Equals(name, safe, StringComparison.Ordinal)) return true;
        return name.StartsWith(safe + " (", StringComparison.Ordinal) && Regex.IsMatch(name[safe.Length..], @"^ \(\d+\)$");
    }

    /// <summary>The stored title if the file/folder name still matches it, otherwise the name (it was renamed in Explorer).</summary>
    private static string TitleFor(string? stored, string name, string fallback)
    {
        if (TitleMatchesName(stored, name, fallback)) return stored ?? "";
        return name;
    }

    /// <summary>
    /// Renames pages saved before 1.0 (<c>.quill</c>, an extension another app also uses) to <c>.quillnote</c>.
    /// A file that can't be renamed right now (open elsewhere) is tried again on the next scan.
    /// </summary>
    internal static void MigrateLegacyPages(string dir)
    {
        foreach (var file in Directory.EnumerateFiles(dir, "*" + PageFile.LegacyExtension))
        {
            if (!file.EndsWith(PageFile.LegacyExtension, StringComparison.OrdinalIgnoreCase)) continue;
            try
            {
                var target = UniquePath(dir, Path.GetFileNameWithoutExtension(file), PageFile.Extension, null);
                File.Move(file, target);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static string UniquePath(string dir, string baseName, string extension, string? allowExisting)
    {
        for (int i = 1; ; i++)
        {
            var candidate = Path.Combine(dir, (i == 1 ? baseName : $"{baseName} ({i})") + extension);
            if (allowExisting is not null && string.Equals(candidate, allowExisting, StringComparison.OrdinalIgnoreCase)) return candidate;
            if (!File.Exists(candidate) && !Directory.Exists(candidate)) return candidate;
        }
    }

    private const int SwapAttempts = 6;

    /// <summary>
    /// Writes to a temp file and swaps it in, so a sync app never uploads half a page. Sync apps briefly lock files
    /// while they upload them, so the swap is retried for about a second before giving up.
    /// </summary>
    internal static void WriteAtomic(string path, byte[] data, int attempts = SwapAttempts)
    {
        var tmp = path + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            fs.Write(data);
            // On the disk, not just in Windows' memory, before it replaces the page: otherwise the power going can leave
            // a page that is empty or full of zeros.
            fs.Flush(flushToDisk: true);
        }
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                File.Move(tmp, path, overwrite: true);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt >= attempts)
                {
                    try { File.Delete(tmp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                    throw;
                }
                Thread.Sleep(50 * attempt);
            }
        }
    }

    // ================================================================ search

    public List<SearchResult> Search(string query, int limit = 50)
    {
        var fts = ToFtsQuery(query);
        if (fts.Length == 0) return new();
        lock (_lock)
        {
            using var cmd = Cmd("""
                SELECT page_id, snippet(page_fts, 2, '[', ']', '…', 12)
                FROM page_fts
                WHERE page_fts MATCH $q
                ORDER BY bm25(page_fts, 0, 5.0, 1.0)
                LIMIT $lim
                """, ("$q", fts), ("$lim", limit));
            using var r = cmd.ExecuteReader();
            var list = new List<SearchResult>();
            while (r.Read())
            {
                if (!_pages.TryGetValue(r.GetString(0), out var p) || !_sections.TryGetValue(p.Header.SectionId, out var s)) continue;
                var nbTitle = _notebooks.TryGetValue(s.Model.NotebookId, out var n) ? n.Model.Title : "";
                list.Add(new SearchResult(p.Header.Id, p.Header.Title, s.Model.Title, nbTitle, r.IsDBNull(1) ? "" : r.GetString(1)));
            }
            return list;
        }
    }

    /// <summary>Turns user text into a safe FTS5 prefix query: every word must match (as a prefix).</summary>
    public static string ToFtsQuery(string query)
    {
        var words = query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Select(w => new string(w.Where(ch => char.IsLetterOrDigit(ch) || ch == '_' || ch == '\'').ToArray()).Replace("'", ""))
            .Where(w => w.Length > 0);
        return string.Join(" ", words.Select(w => $"\"{w}\"*"));
    }

    // ================================================================ settings

    public string? GetSetting(string key)
    {
        lock (_lock)
        {
            using var cmd = Cmd("SELECT value FROM settings WHERE key=$k", ("$k", key));
            return cmd.ExecuteScalar() as string;
        }
    }

    public void SetSetting(string key, string value)
    {
        lock (_lock)
            Exec("INSERT INTO settings(key,value) VALUES($k,$v) ON CONFLICT(key) DO UPDATE SET value=$v", ("$k", key), ("$v", value));
    }

    public Dictionary<string, string> GetAllSettings()
    {
        lock (_lock)
        {
            using var cmd = Cmd("SELECT key, value FROM settings");
            using var r = cmd.ExecuteReader();
            var d = new Dictionary<string, string>();
            while (r.Read()) d[r.GetString(0)] = r.GetString(1);
            return d;
        }
    }

    // ================================================================ helpers

    private static Page HeaderOf(Page p) => new()
    {
        Id = p.Id, SectionId = p.SectionId, Title = p.Title, SortOrder = p.SortOrder, CreatedAt = p.CreatedAt, UpdatedAt = p.UpdatedAt,
    };

    private static Page Copy(Page p) => HeaderOf(p);

    private static Notebook Copy(Notebook n) => new()
    {
        Id = n.Id, Title = n.Title, Color = n.Color, SortOrder = n.SortOrder, CreatedAt = n.CreatedAt, UpdatedAt = n.UpdatedAt,
    };

    private static Section Copy(Section s) => new()
    {
        Id = s.Id, NotebookId = s.NotebookId, Title = s.Title, SortOrder = s.SortOrder, CreatedAt = s.CreatedAt, UpdatedAt = s.UpdatedAt,
    };

    private SqliteCommand Cmd(string sql, params (string Name, object? Value)[] args)
    {
        var cmd = _db.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (n, v) in args) cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
        return cmd;
    }

    private void Exec(string sql, params (string Name, object? Value)[] args)
    {
        using var cmd = Cmd(sql, args);
        cmd.ExecuteNonQuery();
    }

    private object? Scalar(string sql)
    {
        using var cmd = Cmd(sql);
        return cmd.ExecuteScalar();
    }

    private static string S(DateTimeOffset d) => d.ToString("O", CultureInfo.InvariantCulture);
    private static DateTimeOffset D(string s) => DateTimeOffset.Parse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
}
