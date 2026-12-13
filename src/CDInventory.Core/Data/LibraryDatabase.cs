using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using CDInventory.Core.Models;
using Microsoft.Data.Sqlite;

namespace CDInventory.Core.Data;

// The CD library in inventory.db: the albums and tracks tables (schema: docs/database/inventory.db.sql).
// Each method opens its own short-lived connection, the way both apps always have.
public sealed class LibraryDatabase
{
    // The database file this instance reads and writes
    public string FilePath { get; }
    private readonly string _connectionString;

    private LibraryDatabase(string path, string connectionString)
    {
        FilePath = path;
        _connectionString = connectionString;
    }

    // For the desktop, which edits the library. Pooling is off so the file isn't held open between uses
    // (it lives in OneDrive and is copied to the phone).
    public static LibraryDatabase OpenForEditing(string path) =>
        new(path, $"Data Source={path};Pooling=False");

    // For the phone, which only reads its synced copy. Call ReleaseFiles before replacing that copy.
    public static LibraryDatabase OpenReadOnly(string path) =>
        new(path, $"Data Source={path};Mode=ReadOnly");

    // Lets go of any database files still held open by pooled read-only connections
    public static void ReleaseFiles() => SqliteConnection.ClearAllPools();

    private SqliteConnection Connect()
    {
        var conn = new SqliteConnection(_connectionString);
        conn.Open();
        return conn;
    }

    // =====================
    // Reading
    // =====================

    // Every album with its tracks, sorted by Sort Artist (falling back to Artist), then Title
    public List<Album> LoadAllWithTracks()
    {
        using var conn = Connect();

        var allTracks = new Dictionary<string, List<Track>>();
        using (var trackCmd = new SqliteCommand("SELECT UPC, Position, Track_Title, Duration FROM tracks ORDER BY TrackID", conn))
        using (var trackReader = trackCmd.ExecuteReader())
        {
            while (trackReader.Read())
            {
                string upc = trackReader["UPC"]?.ToString() ?? "";
                if (!allTracks.ContainsKey(upc)) allTracks[upc] = new();
                allTracks[upc].Add(ReadTrack(trackReader));
            }
        }

        using var cmd = new SqliteCommand(@"SELECT * FROM albums
                                            ORDER BY COALESCE(NULLIF(SortArtist, ''), Artist) COLLATE NOCASE,
                                                     Title COLLATE NOCASE", conn);
        using var r = cmd.ExecuteReader();
        var albums = new List<Album>();
        while (r.Read())
        {
            var album = ReadAlbum(r);
            if (allTracks.TryGetValue(album.UPC, out var tracks))
                album.Tracks = new ObservableCollection<Track>(tracks);
            albums.Add(album);
        }
        return albums;
    }

    // Albums matching the phone's search box and genre filter, without tracks.
    // search: matched anywhere in Artist or Title. genre: one individual genre (see Genres), or null for all.
    // sortByYear: newest first, then by artist; otherwise by artist, then newest first.
    public List<Album> SearchAlbums(string? search, string? genre, bool sortByYear)
    {
        using var conn = Connect();

        string sql = "SELECT * FROM albums WHERE 1=1";
        if (!string.IsNullOrEmpty(genre))
            sql += " AND (', ' || Genre || ', ') LIKE @genre";
        if (!string.IsNullOrEmpty(search))
            sql += " AND (Artist LIKE @q OR Title LIKE @q)";
        sql += sortByYear
            ? " ORDER BY Year DESC, COALESCE(SortArtist, Artist) ASC"
            : " ORDER BY COALESCE(SortArtist, Artist) ASC, Year DESC";

        using var cmd = new SqliteCommand(sql, conn);
        if (!string.IsNullOrEmpty(search))
            cmd.Parameters.AddWithValue("@q", $"%{search}%");
        if (!string.IsNullOrEmpty(genre))
            cmd.Parameters.AddWithValue("@genre", Genres.LikePattern(genre));

        var albums = new List<Album>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read()) albums.Add(ReadAlbum(reader));
        return albums;
    }

    // An album's tracks in the order Discogs listed them. TrackID is assigned as they're inserted; sorting
    // the Position text instead breaks multi-disc sets ("2-1" would come before "1-10").
    public List<Track> GetTracks(string upc)
    {
        using var conn = Connect();
        using var cmd = new SqliteCommand("SELECT Position, Track_Title, Duration FROM tracks WHERE UPC = @upc ORDER BY TrackID ASC", conn);
        cmd.Parameters.AddWithValue("@upc", upc);

        var tracks = new List<Track>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read()) tracks.Add(ReadTrack(reader));
        return tracks;
    }

    // Every individual genre in the library, once each, alphabetically (case ignored)
    public List<string> GetGenres()
    {
        var individual = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);

        using var conn = Connect();
        using var cmd = new SqliteCommand("SELECT DISTINCT Genre FROM albums WHERE Genre IS NOT NULL AND Genre != ''", conn);
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            foreach (var genre in Genres.Split(reader.GetString(0)))
                individual.Add(genre);
        }
        return new List<string>(individual);
    }

    // =====================
    // Editing (desktop)
    // =====================

    // Saves an album and its tracks together, so a failure can't leave half a CD behind.
    // Throws DuplicateAlbumException, writing nothing, if the UPC is already in the library.
    public void AddAlbum(Album album)
    {
        using var conn = Connect();
        using var tx = conn.BeginTransaction();

        try
        {
            using (var cmd = new SqliteCommand(@"INSERT INTO albums (UPC, Artist, SortArtist, Title, Year, Format, Label, Genre, Styles)
                                                 VALUES (@upc, @artist, @sortArtist, @title, @year, @format, @label, @genre, @styles)", conn, tx))
            {
                AddAlbumParameters(cmd, album);
                cmd.ExecuteNonQuery();
            }
        }
        // A second album with the same UPC breaks the primary key (the message names the constraint)
        catch (SqliteException ex) when (ex.Message.Contains("UNIQUE constraint failed"))
        {
            throw new DuplicateAlbumException(album.UPC, ex);
        }

        foreach (var track in album.Tracks)
        {
            using var tCmd = new SqliteCommand(@"INSERT INTO tracks (UPC, Position, Track_Title, Duration)
                                                 VALUES (@upc, @pos, @title, @dur)", conn, tx);
            tCmd.Parameters.AddWithValue("@upc", album.UPC);
            tCmd.Parameters.AddWithValue("@pos", track.Position);
            tCmd.Parameters.AddWithValue("@title", track.TrackTitle);
            tCmd.Parameters.AddWithValue("@dur", track.Duration);
            tCmd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    // Saves edits to an album's details (its UPC identifies it; tracks are not changed)
    public void UpdateAlbum(Album album)
    {
        using var conn = Connect();
        using var cmd = new SqliteCommand(@"UPDATE albums
                                            SET Artist = @artist, SortArtist = @sortArtist, Title = @title, Year = @year,
                                                Format = @format, Label = @label, Genre = @genre, Styles = @styles
                                            WHERE UPC = @upc", conn);
        AddAlbumParameters(cmd, album);
        cmd.ExecuteNonQuery();
    }

    // Removes an album and its tracks together
    public void DeleteAlbum(string upc)
    {
        using var conn = Connect();
        using var tx = conn.BeginTransaction();

        // SQLite doesn't enforce the ON DELETE CASCADE unless foreign_keys is on, so remove the tracks
        // explicitly; otherwise re-scanning the CD later would show its tracklist twice.
        using (var tCmd = new SqliteCommand("DELETE FROM tracks WHERE UPC = @upc", conn, tx))
        {
            tCmd.Parameters.AddWithValue("@upc", upc);
            tCmd.ExecuteNonQuery();
        }
        using (var cmd = new SqliteCommand("DELETE FROM albums WHERE UPC = @upc", conn, tx))
        {
            cmd.Parameters.AddWithValue("@upc", upc);
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    // =====================
    // Helpers
    // =====================

    private static Album ReadAlbum(SqliteDataReader r) => new()
    {
        UPC = r["UPC"].ToString() ?? "",
        Artist = r["Artist"].ToString() ?? "",
        SortArtist = r["SortArtist"]?.ToString() ?? "",
        Title = r["Title"].ToString() ?? "",
        Year = r["Year"].ToString() ?? "",
        Format = r["Format"].ToString() ?? "",
        Label = r["Label"].ToString() ?? "",
        Genre = r["Genre"]?.ToString() ?? "",
        Styles = r["Styles"]?.ToString() ?? ""
    };

    private static Track ReadTrack(SqliteDataReader r) => new()
    {
        Position = r["Position"]?.ToString() ?? "",
        TrackTitle = r["Track_Title"]?.ToString() ?? "",
        Duration = r["Duration"]?.ToString() ?? ""
    };

    private static void AddAlbumParameters(SqliteCommand cmd, Album album)
    {
        cmd.Parameters.AddWithValue("@upc", album.UPC);
        cmd.Parameters.AddWithValue("@artist", album.Artist);
        cmd.Parameters.AddWithValue("@sortArtist", album.SortArtist);
        cmd.Parameters.AddWithValue("@title", album.Title);
        cmd.Parameters.AddWithValue("@year", album.Year);
        cmd.Parameters.AddWithValue("@format", album.Format);
        cmd.Parameters.AddWithValue("@label", album.Label);
        cmd.Parameters.AddWithValue("@genre", album.Genre);
        cmd.Parameters.AddWithValue("@styles", album.Styles);
    }
}
