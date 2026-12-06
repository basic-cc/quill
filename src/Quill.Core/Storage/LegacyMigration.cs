using System.Globalization;
using Microsoft.Data.Sqlite;
using Quill.Core.Model;

namespace Quill.Core.Storage;

/// <summary>
/// Converts a version 1 library (everything in one <c>quill.db</c> SQLite file plus an <c>attachments</c> folder) into
/// folders and <c>.quillnote</c> files. Ids are kept, so "last opened page" and similar settings still work.
/// The old database is renamed to <c>quill-v1-before-folders.db</c>, not deleted.
/// </summary>
public static class LegacyMigration
{
    public const string LegacyDatabaseName = "quill.db";
    public const string RenamedDatabaseName = "quill-v1-before-folders.db";

    public sealed record Result(int Notebooks, int Sections, int Pages, string? OldDatabaseKeptAt);

    /// <summary>Path of a version 1 database in <paramref name="folder"/>, or null.</summary>
    public static string? Find(string folder)
    {
        var db = Path.Combine(folder, LegacyDatabaseName);
        if (!File.Exists(db)) return null;
        try
        {
            using var c = Open(db, readOnly: true);
            using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT count(*) FROM sqlite_master WHERE type='table' AND name IN ('notebooks','sections','pages','blocks')";
            return Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture) == 4 ? db : null;
        }
        catch (SqliteException) { return null; }
    }

    /// <summary>
    /// Copies everything from <paramref name="databasePath"/> into <paramref name="library"/>. Attachments come from
    /// <paramref name="attachmentsPath"/> (default: the "attachments" folder next to the database).
    /// With <paramref name="keepOldDatabase"/> the database is renamed afterwards so it isn't migrated again.
    /// </summary>
    public static Result Run(string databasePath, Library library, string? attachmentsPath = null, bool keepOldDatabase = true)
    {
        var store = library.Store;
        int nbCount = 0, secCount = 0, pageCount = 0;
        var settings = new List<(string Key, string Value)>();

        using (var db = Open(databasePath, readOnly: false))
        {
            try { Exec(db, "PRAGMA wal_checkpoint(TRUNCATE);"); } catch (SqliteException) { }

            foreach (var row in Rows(db, "SELECT id,title,color,sort,created FROM notebooks ORDER BY sort, created"))
            {
                store.SaveNotebook(new Notebook
                {
                    Id = (string)row[0]!, Title = (string)row[1]!, Color = (uint)(long)row[2]!, SortOrder = (int)(long)row[3]!, CreatedAt = D(row[4]),
                });
                nbCount++;
            }
            foreach (var row in Rows(db, "SELECT id,notebook_id,title,sort,created FROM sections ORDER BY sort, created"))
            {
                if (store.GetNotebook((string)row[1]!) is null) continue;
                store.SaveSection(new Section
                {
                    Id = (string)row[0]!, NotebookId = (string)row[1]!, Title = (string)row[2]!, SortOrder = (int)(long)row[3]!, CreatedAt = D(row[4]),
                });
                secCount++;
            }
            foreach (var row in Rows(db, "SELECT id,section_id,title,sort,created,updated,annotations FROM pages ORDER BY sort, created"))
            {
                var page = new Page
                {
                    Id = (string)row[0]!, SectionId = (string)row[1]!, Title = (string)row[2]!, SortOrder = (int)(long)row[3]!,
                    CreatedAt = D(row[4]), UpdatedAt = D(row[5]), Annotations = StrokeSerializer.Deserialize(row[6] as string),
                };
                if (store.GetSection(page.SectionId) is null) continue;
                foreach (var b in Rows(db, "SELECT id,type,text,checked,indent,height,strokes,image_path,image_w,image_h FROM blocks WHERE page_id=$p ORDER BY sort", ("$p", page.Id)))
                    page.Blocks.Add(new Block
                    {
                        Id = (string)b[0]!, PageId = page.Id, Type = (BlockType)(long)b[1]!, Text = (string)b[2]!, Checked = (long)b[3]! != 0,
                        Indent = (int)(long)b[4]!, Height = (double)b[5]!, Strokes = StrokeSerializer.Deserialize(b[6] as string),
                        ImagePath = b[7] as string, ImageWidth = (double)b[8]!, ImageHeight = (double)b[9]!,
                    });
                store.SavePage(page, touch: false);
                pageCount++;
            }
            try
            {
                foreach (var row in Rows(db, "SELECT key, value FROM settings")) settings.Add(((string)row[0]!, (string)row[1]!));
            }
            catch (SqliteException) { /* no settings table */ }
        }
        SqliteConnection.ClearAllPools();

        // Settings: keep any the new library already has.
        var existing = store.GetAllSettings();
        foreach (var (k, v) in settings)
            if (!existing.ContainsKey(k)) store.SetSetting(k, v);

        // Attachments.
        attachmentsPath ??= Path.Combine(Path.GetDirectoryName(databasePath)!, "attachments");
        if (Directory.Exists(attachmentsPath))
        {
            Directory.CreateDirectory(library.AttachmentsPath);
            foreach (var f in Directory.EnumerateFiles(attachmentsPath, "*", SearchOption.AllDirectories))
            {
                var dest = Path.Combine(library.AttachmentsPath, Path.GetRelativePath(attachmentsPath, f));
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                if (!File.Exists(dest)) File.Copy(f, dest);
            }
        }

        string? keptAt = null;
        if (keepOldDatabase)
        {
            keptAt = Path.Combine(Path.GetDirectoryName(databasePath)!, RenamedDatabaseName);
            for (int i = 2; File.Exists(keptAt); i++)
                keptAt = Path.Combine(Path.GetDirectoryName(databasePath)!, $"quill-v1-before-folders-{i}.db");
            File.Move(databasePath, keptAt);
            foreach (var suffix in new[] { "-wal", "-shm" })
                try { if (File.Exists(databasePath + suffix)) File.Delete(databasePath + suffix); } catch (IOException) { }
        }
        return new Result(nbCount, secCount, pageCount, keptAt);
    }

    private static SqliteConnection Open(string path, bool readOnly)
    {
        var c = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = readOnly ? SqliteOpenMode.ReadOnly : SqliteOpenMode.ReadWrite,
            Pooling = false,
        }.ToString());
        c.Open();
        return c;
    }

    private static void Exec(SqliteConnection db, string sql)
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private static List<object?[]> Rows(SqliteConnection db, string sql, params (string Name, object Value)[] args)
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (n, v) in args) cmd.Parameters.AddWithValue(n, v);
        using var r = cmd.ExecuteReader();
        var rows = new List<object?[]>();
        while (r.Read())
        {
            var row = new object?[r.FieldCount];
            for (int i = 0; i < r.FieldCount; i++) row[i] = r.IsDBNull(i) ? null : r.GetValue(i);
            rows.Add(row);
        }
        return rows;
    }

    private static DateTimeOffset D(object? v) =>
        v is string s && DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var d) ? d : DateTimeOffset.UtcNow;
}
