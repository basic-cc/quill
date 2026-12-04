using System.Globalization;
using System.Text;
using Quill.Core.Model;
using Microsoft.Data.Sqlite;

namespace Quill.Core.Storage;

/// <summary>
/// All persistence for notebooks, sections, pages and blocks. One SQLite file per library.
/// Thread-safe: every call takes a lock, so the UI thread and background backups can share it.
/// </summary>
public sealed class NotebookStore : IDisposable
{
    public const int SchemaVersion = 1;

    private readonly SqliteConnection _db;
    private readonly object _lock = new();

    public string DatabasePath { get; }

    public NotebookStore(string databasePath)
    {
        DatabasePath = databasePath;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(databasePath))!);
        _db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Pooling = false,
        }.ToString());
        _db.Open();
        Exec("PRAGMA journal_mode=WAL; PRAGMA foreign_keys=ON; PRAGMA synchronous=NORMAL;");
        Migrate();
    }

    public void Dispose()
    {
        lock (_lock)
        {
            try { Exec("PRAGMA wal_checkpoint(TRUNCATE);"); } catch { /* closing anyway */ }
            _db.Dispose();
        }
    }

    // ---------------------------------------------------------------- schema

    private void Migrate()
    {
        var version = Convert.ToInt32(Scalar("PRAGMA user_version;"), CultureInfo.InvariantCulture);
        if (version < 1)
        {
            Exec("""
                CREATE TABLE IF NOT EXISTS notebooks(
                    id TEXT PRIMARY KEY, title TEXT NOT NULL, color INTEGER NOT NULL, sort INTEGER NOT NULL,
                    created TEXT NOT NULL, updated TEXT NOT NULL);
                CREATE TABLE IF NOT EXISTS sections(
                    id TEXT PRIMARY KEY, notebook_id TEXT NOT NULL REFERENCES notebooks(id) ON DELETE CASCADE,
                    title TEXT NOT NULL, sort INTEGER NOT NULL, created TEXT NOT NULL, updated TEXT NOT NULL);
                CREATE TABLE IF NOT EXISTS pages(
                    id TEXT PRIMARY KEY, section_id TEXT NOT NULL REFERENCES sections(id) ON DELETE CASCADE,
                    title TEXT NOT NULL, sort INTEGER NOT NULL, created TEXT NOT NULL, updated TEXT NOT NULL,
                    annotations TEXT NOT NULL DEFAULT '[]');
                CREATE TABLE IF NOT EXISTS blocks(
                    id TEXT PRIMARY KEY, page_id TEXT NOT NULL REFERENCES pages(id) ON DELETE CASCADE,
                    type INTEGER NOT NULL, sort INTEGER NOT NULL, text TEXT NOT NULL, checked INTEGER NOT NULL,
                    indent INTEGER NOT NULL, height REAL NOT NULL, strokes TEXT NOT NULL,
                    image_path TEXT, image_w REAL NOT NULL DEFAULT 0, image_h REAL NOT NULL DEFAULT 0);
                CREATE INDEX IF NOT EXISTS ix_sections_nb ON sections(notebook_id, sort);
                CREATE INDEX IF NOT EXISTS ix_pages_section ON pages(section_id, sort);
                CREATE INDEX IF NOT EXISTS ix_blocks_page ON blocks(page_id, sort);
                CREATE TABLE IF NOT EXISTS settings(key TEXT PRIMARY KEY, value TEXT NOT NULL);
                CREATE VIRTUAL TABLE IF NOT EXISTS page_fts USING fts5(page_id UNINDEXED, title, body, tokenize='unicode61 remove_diacritics 2');
                PRAGMA user_version = 1;
                """);
        }
    }

    // ---------------------------------------------------------------- notebooks

    public List<Notebook> GetNotebooks()
    {
        lock (_lock)
        {
            using var cmd = Cmd("SELECT id,title,color,sort,created,updated FROM notebooks ORDER BY sort, created");
            using var r = cmd.ExecuteReader();
            var list = new List<Notebook>();
            while (r.Read())
                list.Add(new Notebook
                {
                    Id = r.GetString(0), Title = r.GetString(1), Color = (uint)r.GetInt64(2), SortOrder = r.GetInt32(3),
                    CreatedAt = D(r.GetString(4)), UpdatedAt = D(r.GetString(5)),
                });
            return list;
        }
    }

    public Notebook CreateNotebook(string title)
    {
        var nb = new Notebook { Title = title, SortOrder = NextSort("notebooks", null, null) };
        SaveNotebook(nb);
        return nb;
    }

    public void SaveNotebook(Notebook nb)
    {
        lock (_lock)
        {
            nb.UpdatedAt = DateTimeOffset.UtcNow;
            using var cmd = Cmd("""
                INSERT INTO notebooks(id,title,color,sort,created,updated) VALUES($id,$t,$c,$s,$cr,$up)
                ON CONFLICT(id) DO UPDATE SET title=$t,color=$c,sort=$s,updated=$up
                """,
                ("$id", nb.Id), ("$t", nb.Title), ("$c", (long)nb.Color), ("$s", nb.SortOrder),
                ("$cr", S(nb.CreatedAt)), ("$up", S(nb.UpdatedAt)));
            cmd.ExecuteNonQuery();
        }
    }

    public void DeleteNotebook(string id)
    {
        lock (_lock)
        {
            using var tx = _db.BeginTransaction();
            Exec("DELETE FROM page_fts WHERE page_id IN (SELECT p.id FROM pages p JOIN sections s ON p.section_id=s.id WHERE s.notebook_id=$id)", ("$id", id));
            Exec("DELETE FROM notebooks WHERE id=$id", ("$id", id));
            tx.Commit();
        }
    }

    // ---------------------------------------------------------------- sections

    public List<Section> GetSections(string notebookId)
    {
        lock (_lock)
        {
            using var cmd = Cmd("SELECT id,notebook_id,title,sort,created,updated FROM sections WHERE notebook_id=$nb ORDER BY sort, created", ("$nb", notebookId));
            using var r = cmd.ExecuteReader();
            var list = new List<Section>();
            while (r.Read())
                list.Add(new Section
                {
                    Id = r.GetString(0), NotebookId = r.GetString(1), Title = r.GetString(2), SortOrder = r.GetInt32(3),
                    CreatedAt = D(r.GetString(4)), UpdatedAt = D(r.GetString(5)),
                });
            return list;
        }
    }

    public Section? GetSection(string id)
    {
        lock (_lock)
        {
            using var cmd = Cmd("SELECT notebook_id FROM sections WHERE id=$id", ("$id", id));
            var nb = cmd.ExecuteScalar() as string;
            return nb is null ? null : GetSections(nb).FirstOrDefault(s => s.Id == id);
        }
    }

    public Section CreateSection(string notebookId, string title)
    {
        var s = new Section { NotebookId = notebookId, Title = title, SortOrder = NextSort("sections", "notebook_id", notebookId) };
        SaveSection(s);
        return s;
    }

    public void SaveSection(Section s)
    {
        lock (_lock)
        {
            s.UpdatedAt = DateTimeOffset.UtcNow;
            using var cmd = Cmd("""
                INSERT INTO sections(id,notebook_id,title,sort,created,updated) VALUES($id,$nb,$t,$s,$cr,$up)
                ON CONFLICT(id) DO UPDATE SET notebook_id=$nb,title=$t,sort=$s,updated=$up
                """,
                ("$id", s.Id), ("$nb", s.NotebookId), ("$t", s.Title), ("$s", s.SortOrder),
                ("$cr", S(s.CreatedAt)), ("$up", S(s.UpdatedAt)));
            cmd.ExecuteNonQuery();
        }
    }

    public void DeleteSection(string id)
    {
        lock (_lock)
        {
            using var tx = _db.BeginTransaction();
            Exec("DELETE FROM page_fts WHERE page_id IN (SELECT id FROM pages WHERE section_id=$id)", ("$id", id));
            Exec("DELETE FROM sections WHERE id=$id", ("$id", id));
            tx.Commit();
        }
    }

    // ---------------------------------------------------------------- pages

    /// <summary>Page headers only (no blocks), for the navigation tree.</summary>
    public List<Page> GetPages(string sectionId)
    {
        lock (_lock)
        {
            using var cmd = Cmd("SELECT id,section_id,title,sort,created,updated FROM pages WHERE section_id=$s ORDER BY sort, created", ("$s", sectionId));
            using var r = cmd.ExecuteReader();
            var list = new List<Page>();
            while (r.Read())
                list.Add(new Page
                {
                    Id = r.GetString(0), SectionId = r.GetString(1), Title = r.GetString(2), SortOrder = r.GetInt32(3),
                    CreatedAt = D(r.GetString(4)), UpdatedAt = D(r.GetString(5)),
                });
            return list;
        }
    }

    /// <summary>Full page including blocks and annotations.</summary>
    public Page? LoadPage(string id)
    {
        lock (_lock)
        {
            Page page;
            using (var cmd = Cmd("SELECT id,section_id,title,sort,created,updated,annotations FROM pages WHERE id=$id", ("$id", id)))
            using (var r = cmd.ExecuteReader())
            {
                if (!r.Read()) return null;
                page = new Page
                {
                    Id = r.GetString(0), SectionId = r.GetString(1), Title = r.GetString(2), SortOrder = r.GetInt32(3),
                    CreatedAt = D(r.GetString(4)), UpdatedAt = D(r.GetString(5)),
                    Annotations = StrokeSerializer.Deserialize(r.GetString(6)),
                };
            }
            using (var cmd = Cmd("SELECT id,type,sort,text,checked,indent,height,strokes,image_path,image_w,image_h FROM blocks WHERE page_id=$id ORDER BY sort", ("$id", id)))
            using (var r = cmd.ExecuteReader())
            {
                while (r.Read())
                    page.Blocks.Add(new Block
                    {
                        Id = r.GetString(0), PageId = id, Type = (BlockType)r.GetInt32(1), SortOrder = r.GetInt32(2),
                        Text = r.GetString(3), Checked = r.GetInt32(4) != 0, Indent = r.GetInt32(5), Height = r.GetDouble(6),
                        Strokes = StrokeSerializer.Deserialize(r.GetString(7)),
                        ImagePath = r.IsDBNull(8) ? null : r.GetString(8), ImageWidth = r.GetDouble(9), ImageHeight = r.GetDouble(10),
                    });
            }
            return page;
        }
    }

    public Page CreatePage(string sectionId, string title = "")
    {
        var p = new Page { SectionId = sectionId, Title = title, SortOrder = NextSort("pages", "section_id", sectionId) };
        p.Blocks.Add(new Block { PageId = p.Id, Type = BlockType.Paragraph });
        SavePage(p);
        return p;
    }

    /// <summary>Writes the page header, every block (replacing the old ones) and the search index in one transaction.</summary>
    public void SavePage(Page page)
    {
        lock (_lock)
        {
            page.UpdatedAt = DateTimeOffset.UtcNow;
            using var tx = _db.BeginTransaction();
            Exec("""
                INSERT INTO pages(id,section_id,title,sort,created,updated,annotations) VALUES($id,$s,$t,$o,$cr,$up,$a)
                ON CONFLICT(id) DO UPDATE SET section_id=$s,title=$t,sort=$o,updated=$up,annotations=$a
                """,
                ("$id", page.Id), ("$s", page.SectionId), ("$t", page.Title), ("$o", page.SortOrder),
                ("$cr", S(page.CreatedAt)), ("$up", S(page.UpdatedAt)), ("$a", StrokeSerializer.Serialize(page.Annotations)));

            Exec("DELETE FROM blocks WHERE page_id=$id", ("$id", page.Id));
            using (var ins = Cmd("""
                INSERT INTO blocks(id,page_id,type,sort,text,checked,indent,height,strokes,image_path,image_w,image_h)
                VALUES($id,$p,$ty,$o,$tx,$ch,$in,$h,$st,$ip,$iw,$ih)
                """))
            {
                var pars = new[] { "$id", "$p", "$ty", "$o", "$tx", "$ch", "$in", "$h", "$st", "$ip", "$iw", "$ih" }
                    .Select(n => ins.Parameters.Add(new SqliteParameter(n, DBNull.Value))).ToArray();
                for (int i = 0; i < page.Blocks.Count; i++)
                {
                    var b = page.Blocks[i];
                    b.PageId = page.Id;
                    b.SortOrder = i;
                    pars[0].Value = b.Id; pars[1].Value = page.Id; pars[2].Value = (int)b.Type; pars[3].Value = i;
                    pars[4].Value = b.Text ?? ""; pars[5].Value = b.Checked ? 1 : 0; pars[6].Value = b.Indent;
                    pars[7].Value = b.Height; pars[8].Value = StrokeSerializer.Serialize(b.Strokes);
                    pars[9].Value = (object?)b.ImagePath ?? DBNull.Value; pars[10].Value = b.ImageWidth; pars[11].Value = b.ImageHeight;
                    ins.ExecuteNonQuery();
                }
            }

            Exec("DELETE FROM page_fts WHERE page_id=$id", ("$id", page.Id));
            var body = new StringBuilder();
            foreach (var b in page.Blocks)
                if (!string.IsNullOrWhiteSpace(b.Text)) body.AppendLine(b.Text);
            Exec("INSERT INTO page_fts(page_id,title,body) VALUES($id,$t,$b)", ("$id", page.Id), ("$t", page.Title), ("$b", body.ToString()));
            tx.Commit();
        }
    }

    /// <summary>Updates only title/section/sort (used by rename and drag reorder).</summary>
    public void SavePageHeader(Page page)
    {
        lock (_lock)
        {
            page.UpdatedAt = DateTimeOffset.UtcNow;
            Exec("UPDATE pages SET title=$t, section_id=$s, sort=$o, updated=$up WHERE id=$id",
                ("$id", page.Id), ("$t", page.Title), ("$s", page.SectionId), ("$o", page.SortOrder), ("$up", S(page.UpdatedAt)));
            Exec("UPDATE page_fts SET title=$t WHERE page_id=$id", ("$id", page.Id), ("$t", page.Title));
        }
    }

    public void DeletePage(string id)
    {
        lock (_lock)
        {
            using var tx = _db.BeginTransaction();
            Exec("DELETE FROM page_fts WHERE page_id=$id", ("$id", id));
            Exec("DELETE FROM pages WHERE id=$id", ("$id", id));
            tx.Commit();
        }
    }

    // ---------------------------------------------------------------- search

    public List<SearchResult> Search(string query, int limit = 50)
    {
        var fts = ToFtsQuery(query);
        if (fts.Length == 0) return new();
        lock (_lock)
        {
            using var cmd = Cmd("""
                SELECT f.page_id, p.title, s.title, n.title,
                       snippet(page_fts, 2, '[', ']', '…', 12)
                FROM page_fts f
                JOIN pages p ON p.id = f.page_id
                JOIN sections s ON s.id = p.section_id
                JOIN notebooks n ON n.id = s.notebook_id
                WHERE page_fts MATCH $q
                ORDER BY bm25(page_fts, 0, 5.0, 1.0)
                LIMIT $lim
                """, ("$q", fts), ("$lim", limit));
            using var r = cmd.ExecuteReader();
            var list = new List<SearchResult>();
            while (r.Read())
                list.Add(new SearchResult(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.IsDBNull(4) ? "" : r.GetString(4)));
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

    // ---------------------------------------------------------------- settings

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

    /// <summary>Copies a consistent snapshot of the database to <paramref name="destinationPath"/> (SQLite online backup).</summary>
    public void BackupDatabaseTo(string destinationPath)
    {
        lock (_lock)
        {
            if (File.Exists(destinationPath)) File.Delete(destinationPath);
            using var dest = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = destinationPath, Pooling = false }.ToString());
            dest.Open();
            _db.BackupDatabase(dest);
        }
    }

    // ---------------------------------------------------------------- helpers

    private int NextSort(string table, string? parentColumn, string? parentId)
    {
        lock (_lock)
        {
            var sql = parentColumn is null
                ? $"SELECT COALESCE(MAX(sort),-1)+1 FROM {table}"
                : $"SELECT COALESCE(MAX(sort),-1)+1 FROM {table} WHERE {parentColumn}=$p";
            using var cmd = Cmd(sql, ("$p", parentId ?? ""));
            return Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
        }
    }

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
