using System;
using System.Collections.Generic;
using CDInventory.Core.Models;
using Microsoft.Data.Sqlite;

namespace CDInventory.Core.Data;

// Reads, writes and merges wishlist.db files, for both apps.
//
// Rows are identified across devices by Artist + Title (WishID is local to each file), deletes are soft
// (Deleted = 1) so they can propagate, and every change stamps Modified (UTC ISO-8601, which sorts as text)
// so the newest version wins a merge.
public static class WishlistStore
{
    public static string UtcStamp() => DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'");

    // Pooling is off so no connection keeps the file open while it is being copied or replaced
    public static SqliteConnection Open(string path)
    {
        var conn = new SqliteConnection($"Data Source={path};Pooling=False");
        conn.Open();
        return conn;
    }

    public static bool HasWishlistTable(SqliteConnection conn)
    {
        using var cmd = new SqliteCommand("SELECT count(*) FROM sqlite_master WHERE type = 'table' AND name = 'wishlist'", conn);
        return Convert.ToInt64(cmd.ExecuteScalar()) > 0;
    }

    public static void EnsureSchema(SqliteConnection conn)
    {
        Execute(conn, @"CREATE TABLE IF NOT EXISTS wishlist (
                            WishID INTEGER PRIMARY KEY AUTOINCREMENT,
                            Artist TEXT,
                            Title TEXT NOT NULL,
                            Format TEXT,
                            Notes TEXT,
                            DateAdded TEXT,
                            Modified TEXT,
                            Deleted INTEGER NOT NULL DEFAULT 0
                        )");

        // Upgrade wishlists created before sync support existed
        var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var cmd = new SqliteCommand("PRAGMA table_info(wishlist)", conn))
        using (var reader = cmd.ExecuteReader())
        {
            while (reader.Read()) columns.Add(reader["name"].ToString() ?? "");
        }

        if (!columns.Contains("Modified")) Execute(conn, "ALTER TABLE wishlist ADD COLUMN Modified TEXT");
        if (!columns.Contains("Deleted")) Execute(conn, "ALTER TABLE wishlist ADD COLUMN Deleted INTEGER NOT NULL DEFAULT 0");

        Execute(conn, "UPDATE wishlist SET Modified = COALESCE(DateAdded, '2000-01-01') || 'T00:00:00.000Z' WHERE Modified IS NULL");
    }

    // The live (not deleted) targets, newest first. Creates the file and table if they don't exist yet.
    public static List<WishlistItem> LoadLive(string path)
    {
        var items = new List<WishlistItem>();
        using var conn = Open(path);
        EnsureSchema(conn);

        using var cmd = new SqliteCommand("SELECT WishID, Artist, Title, Format, Notes, DateAdded FROM wishlist WHERE Deleted = 0 ORDER BY DateAdded DESC", conn);
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            items.Add(new WishlistItem
            {
                WishID = Convert.ToInt32(reader["WishID"]),
                Artist = reader["Artist"]?.ToString() ?? "",
                Title = reader["Title"]?.ToString() ?? "",
                Format = reader["Format"]?.ToString() ?? "",
                Notes = reader["Notes"]?.ToString() ?? "",
                DateAdded = reader["DateAdded"]?.ToString() ?? ""
            });
        }
        return items;
    }

    // Adds a target. Re-adding one that exists (or was deleted) revives and updates that row instead of
    // duplicating it; Artist and Title are matched ignoring case and surrounding spaces.
    public static void AddOrRevive(string path, string artist, string title, string format, string notes)
    {
        using var conn = Open(path);
        EnsureSchema(conn);

        using var cmd = new SqliteCommand(@"UPDATE wishlist
                                            SET Format = @format, Notes = @notes, Deleted = 0, Modified = @modified
                                            WHERE lower(trim(Artist)) = lower(@artist) AND lower(trim(Title)) = lower(@title)", conn);
        cmd.Parameters.AddWithValue("@artist", artist.Trim());
        cmd.Parameters.AddWithValue("@title", title.Trim());
        cmd.Parameters.AddWithValue("@format", format);
        cmd.Parameters.AddWithValue("@notes", notes);
        cmd.Parameters.AddWithValue("@modified", UtcStamp());

        if (cmd.ExecuteNonQuery() == 0)
        {
            cmd.CommandText = @"INSERT INTO wishlist (Artist, Title, Format, Notes, DateAdded, Modified, Deleted)
                                VALUES (@artist, @title, @format, @notes, @dateAdded, @modified, 0)";
            cmd.Parameters.AddWithValue("@dateAdded", DateTime.Now.ToString("yyyy-MM-dd"));
            cmd.ExecuteNonQuery();
        }
    }

    // Marks a target deleted (matched on Artist + Title, since IDs are local to each file), so the removal
    // reaches the other device at the next sync
    public static void SoftDelete(string path, string artist, string title)
    {
        using var conn = Open(path);
        using var cmd = new SqliteCommand("UPDATE wishlist SET Deleted = 1, Modified = @modified WHERE Artist = @artist AND Title = @title", conn);
        cmd.Parameters.AddWithValue("@modified", UtcStamp());
        cmd.Parameters.AddWithValue("@artist", artist);
        cmd.Parameters.AddWithValue("@title", title);
        cmd.ExecuteNonQuery();
    }

    // Brings both files to the same contents: for each Artist + Title, the most recently modified row wins.
    // No VACUUM is run, so neither file ever gets smaller; the phone's wishlist sync relies on that (see
    // MainView.BtnSyncWish_Click in CDInventory.Mobile).
    // Returns the number of live targets after the merge.
    public static int Merge(string localPath, string remotePath)
    {
        using var local = Open(localPath);
        using var remote = Open(remotePath);
        EnsureSchema(local);
        EnsureSchema(remote);

        var localRows = ReadAll(local);
        var remoteRows = ReadAll(remote);

        var winners = new Dictionary<string, Row>();
        foreach (var row in localRows) Consider(winners, row);
        foreach (var row in remoteRows) Consider(winners, row);

        Apply(local, localRows, winners);
        Apply(remote, remoteRows, winners);

        int live = 0;
        foreach (var row in winners.Values) if (!row.Deleted) live++;
        return live;
    }

    private static void Consider(Dictionary<string, Row> winners, Row row)
    {
        // On a timestamp tie, prefer the delete so removals stick
        if (!winners.TryGetValue(row.Key, out var current)
            || string.CompareOrdinal(row.Modified, current.Modified) > 0
            || (row.Modified == current.Modified && row.Deleted && !current.Deleted))
        {
            winners[row.Key] = row;
        }
    }

    private static void Apply(SqliteConnection conn, List<Row> existing, Dictionary<string, Row> winners)
    {
        using var tx = conn.BeginTransaction();

        var seen = new HashSet<string>();
        foreach (var row in existing)
        {
            if (!seen.Add(row.Key))
            {
                // A duplicate of a target already handled in this file
                using var del = new SqliteCommand("DELETE FROM wishlist WHERE WishID = @id", conn, tx);
                del.Parameters.AddWithValue("@id", row.WishID);
                del.ExecuteNonQuery();
                continue;
            }

            var w = winners[row.Key];
            if (row.SameAs(w)) continue;

            using var cmd = new SqliteCommand(@"UPDATE wishlist SET Artist = @artist, Title = @title, Format = @format, Notes = @notes,
                                                DateAdded = @dateAdded, Modified = @modified, Deleted = @deleted
                                                WHERE WishID = @id", conn, tx);
            AddParameters(cmd, w);
            cmd.Parameters.AddWithValue("@id", row.WishID);
            cmd.ExecuteNonQuery();
        }

        foreach (var w in winners.Values)
        {
            if (seen.Contains(w.Key)) continue;

            using var cmd = new SqliteCommand(@"INSERT INTO wishlist (Artist, Title, Format, Notes, DateAdded, Modified, Deleted)
                                                VALUES (@artist, @title, @format, @notes, @dateAdded, @modified, @deleted)", conn, tx);
            AddParameters(cmd, w);
            cmd.ExecuteNonQuery();
        }

        tx.Commit();
    }

    private static void AddParameters(SqliteCommand cmd, Row r)
    {
        cmd.Parameters.AddWithValue("@artist", r.Artist);
        cmd.Parameters.AddWithValue("@title", r.Title);
        cmd.Parameters.AddWithValue("@format", r.Format);
        cmd.Parameters.AddWithValue("@notes", r.Notes);
        cmd.Parameters.AddWithValue("@dateAdded", r.DateAdded);
        cmd.Parameters.AddWithValue("@modified", r.Modified);
        cmd.Parameters.AddWithValue("@deleted", r.Deleted ? 1 : 0);
    }

    private static List<Row> ReadAll(SqliteConnection conn)
    {
        var rows = new List<Row>();
        using var cmd = new SqliteCommand("SELECT WishID, Artist, Title, Format, Notes, DateAdded, Modified, Deleted FROM wishlist", conn);
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            rows.Add(new Row
            {
                WishID = reader.GetInt64(0),
                Artist = reader["Artist"]?.ToString() ?? "",
                Title = reader["Title"]?.ToString() ?? "",
                Format = reader["Format"]?.ToString() ?? "",
                Notes = reader["Notes"]?.ToString() ?? "",
                DateAdded = reader["DateAdded"]?.ToString() ?? "",
                Modified = reader["Modified"]?.ToString() ?? "",
                Deleted = Convert.ToInt64(reader["Deleted"]) != 0
            });
        }
        return rows;
    }

    private static void Execute(SqliteConnection conn, string sql)
    {
        using var cmd = new SqliteCommand(sql, conn);
        cmd.ExecuteNonQuery();
    }

    private class Row
    {
        public long WishID;
        public string Artist = "", Title = "", Format = "", Notes = "", DateAdded = "", Modified = "";
        public bool Deleted;

        public string Key => $"{Artist.Trim().ToLowerInvariant()}\u001F{Title.Trim().ToLowerInvariant()}";

        public bool SameAs(Row o) => Artist == o.Artist && Title == o.Title && Format == o.Format && Notes == o.Notes
                                     && DateAdded == o.DateAdded && Modified == o.Modified && Deleted == o.Deleted;
    }
}
