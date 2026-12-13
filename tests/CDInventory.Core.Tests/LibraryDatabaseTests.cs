using System.Linq;
using CDInventory.Core.Data;
using CDInventory.Core.Models;
using Microsoft.Data.Sqlite;
using Xunit;

namespace CDInventory.Core.Tests;

public class LibraryDatabaseTests
{
    private static Album MakeAlbum(string upc, string artist, string title, string sortArtist = "", string year = "2000",
                                   string genre = "Rock", params string[] trackPositions)
    {
        var album = new Album { UPC = upc, Artist = artist, SortArtist = sortArtist, Title = title, Year = year,
                                Format = "CD", Label = "Label", Genre = genre, Styles = "" };
        foreach (var pos in trackPositions)
            album.Tracks.Add(new Track { Position = pos, TrackTitle = $"Track {pos}", Duration = "3:00" });
        return album;
    }

    [Fact]
    public void A_multi_disc_set_keeps_its_tracks_in_Discogs_order()
    {
        using var tmp = new TempFolder();
        var db = LibraryDatabase.OpenForEditing(tmp.NewInventory());
        var positions = Enumerable.Range(1, 12).Select(n => $"1-{n}").Concat(new[] { "2-1", "2-2" }).ToArray();
        db.AddAlbum(MakeAlbum("111", "Bach", "Goldberg Variations", trackPositions: positions));

        Assert.Equal(positions, db.GetTracks("111").Select(t => t.Position).ToArray());
        Assert.Equal(positions, Assert.Single(db.LoadAllWithTracks()).Tracks.Select(t => t.Position).ToArray());
    }

    [Fact]
    public void The_library_sorts_by_Sort_Artist_then_Title_ignoring_case()
    {
        using var tmp = new TempFolder();
        var db = LibraryDatabase.OpenForEditing(tmp.NewInventory());
        db.AddAlbum(MakeAlbum("1", "beck", "Odelay"));
        db.AddAlbum(MakeAlbum("2", "The Beatles", "Revolver", sortArtist: "Beatles, The"));
        db.AddAlbum(MakeAlbum("3", "ABBA", "Arrival"));
        db.AddAlbum(MakeAlbum("4", "The Beatles", "Abbey Road", sortArtist: "Beatles, The"));

        var titles = db.LoadAllWithTracks().Select(a => a.Title).ToArray();

        Assert.Equal(new[] { "Arrival", "Abbey Road", "Revolver", "Odelay" }, titles);
    }

    [Fact]
    public void Adding_a_CD_that_is_already_there_fails_and_writes_nothing()
    {
        using var tmp = new TempFolder();
        var db = LibraryDatabase.OpenForEditing(tmp.NewInventory());
        db.AddAlbum(MakeAlbum("123", "Miles Davis", "Kind of Blue", trackPositions: new[] { "1", "2" }));

        var ex = Assert.Throws<DuplicateAlbumException>(() =>
            db.AddAlbum(MakeAlbum("123", "Someone Else", "Other", trackPositions: new[] { "1", "2", "3" })));

        Assert.Equal("123", ex.UPC);
        Assert.Equal("Kind of Blue", Assert.Single(db.LoadAllWithTracks()).Title);
        Assert.Equal(2, db.GetTracks("123").Count);
    }

    [Fact]
    public void Edits_are_saved()
    {
        using var tmp = new TempFolder();
        var db = LibraryDatabase.OpenForEditing(tmp.NewInventory());
        var album = MakeAlbum("123", "Miles Davis", "Kind of Blue");
        db.AddAlbum(album);

        album.Year = "1959";
        album.Genre = "Jazz";
        db.UpdateAlbum(album);

        var saved = Assert.Single(db.LoadAllWithTracks());
        Assert.Equal("1959", saved.Year);
        Assert.Equal("Jazz", saved.Genre);
    }

    [Fact]
    public void Deleting_a_CD_removes_its_tracks_too()
    {
        using var tmp = new TempFolder();
        string path = tmp.NewInventory();
        var db = LibraryDatabase.OpenForEditing(path);
        db.AddAlbum(MakeAlbum("123", "Miles Davis", "Kind of Blue", trackPositions: new[] { "1", "2" }));

        db.DeleteAlbum("123");

        Assert.Empty(db.LoadAllWithTracks());
        Assert.Equal(0, TempFolder.Scalar(path, "SELECT count(*) FROM tracks"));
    }

    [Fact]
    public void Empty_columns_come_back_as_empty_text()
    {
        using var tmp = new TempFolder();
        string path = tmp.NewInventory();
        TempFolder.Execute(path, "INSERT INTO albums (UPC, Artist, Title) VALUES ('9', 'Artist', 'Title')");

        var album = Assert.Single(LibraryDatabase.OpenReadOnly(path).SearchAlbums(null, null, false));

        Assert.Equal("", album.SortArtist);
        Assert.Equal("", album.Genre);
        Assert.Equal("", album.Year);
    }

    [Fact]
    public void Phone_genre_filter_matches_albums_that_include_the_genre()
    {
        using var tmp = new TempFolder();
        string path = tmp.NewInventory();
        var editor = LibraryDatabase.OpenForEditing(path);
        editor.AddAlbum(MakeAlbum("1", "Bernstein", "West Side Story", genre: "Classical, Stage & Screen"));
        editor.AddAlbum(MakeAlbum("2", "Karajan", "Beethoven 9", genre: "Classical"));
        editor.AddAlbum(MakeAlbum("3", "James Brown", "Live at the Apollo", genre: "Funk / Soul"));

        var phone = LibraryDatabase.OpenReadOnly(path);

        Assert.Equal(new[] { "1", "2" }, phone.SearchAlbums(null, "Classical", false).Select(a => a.UPC).OrderBy(u => u));
        Assert.Empty(phone.SearchAlbums(null, "Soul", false));
        Assert.Equal(new[] { "Classical", "Funk / Soul", "Stage & Screen" }, phone.GetGenres());
    }

    [Fact]
    public void Phone_search_matches_artist_or_title_and_sorts_either_way()
    {
        using var tmp = new TempFolder();
        string path = tmp.NewInventory();
        var editor = LibraryDatabase.OpenForEditing(path);
        editor.AddAlbum(MakeAlbum("1", "Miles Davis", "Kind of Blue", sortArtist: "Miles Davis", year: "1959"));
        editor.AddAlbum(MakeAlbum("2", "Bill Evans", "Blue in Green", sortArtist: "Bill Evans", year: "1974"));
        editor.AddAlbum(MakeAlbum("3", "ABBA", "Arrival", sortArtist: "ABBA", year: "1976"));

        var phone = LibraryDatabase.OpenReadOnly(path);

        Assert.Equal(new[] { "2", "1" }, phone.SearchAlbums("blue", null, sortByYear: false).Select(a => a.UPC));
        Assert.Equal(new[] { "2", "1" }, phone.SearchAlbums("BLUE", null, sortByYear: true).Select(a => a.UPC));
        Assert.Single(phone.SearchAlbums("davis", null, false));
    }

    [Fact]
    public void The_phone_cannot_change_its_copy_of_the_library()
    {
        using var tmp = new TempFolder();
        string path = tmp.NewInventory();
        LibraryDatabase.OpenForEditing(path).AddAlbum(MakeAlbum("1", "Miles Davis", "Kind of Blue"));

        var phone = LibraryDatabase.OpenReadOnly(path);

        Assert.Throws<SqliteException>(() => phone.DeleteAlbum("1"));
        Assert.Single(phone.SearchAlbums(null, null, false));
    }
}
