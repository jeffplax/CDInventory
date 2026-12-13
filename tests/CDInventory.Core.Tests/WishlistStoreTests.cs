using System.Linq;
using CDInventory.Core.Data;
using Xunit;

namespace CDInventory.Core.Tests;

// The wishlist is the one file both devices write to, so a mistake here loses targets without any error
public class WishlistStoreTests
{
    private static void InsertRow(string db, string artist, string title, string modified, bool deleted, string notes = "")
    {
        TempFolder.Execute(db, @"INSERT INTO wishlist (Artist, Title, Format, Notes, DateAdded, Modified, Deleted)
                                 VALUES (@a, @t, 'CD', @n, '2026-01-01', @m, @d)",
            ("@a", artist), ("@t", title), ("@n", notes), ("@m", modified), ("@d", deleted ? 1 : 0));
    }

    private static void CreateEmpty(string db)
    {
        using var conn = WishlistStore.Open(db);
        WishlistStore.EnsureSchema(conn);
    }

    [Fact]
    public void Adding_a_deleted_target_again_revives_it_instead_of_duplicating_it()
    {
        using var tmp = new TempFolder();
        string db = tmp.File("wishlist.db");

        WishlistStore.AddOrRevive(db, "Miles Davis", "Kind of Blue", "CD", "");
        WishlistStore.SoftDelete(db, "Miles Davis", "Kind of Blue");
        Assert.Empty(WishlistStore.LoadLive(db));

        // Different case and stray spaces still match the same target
        WishlistStore.AddOrRevive(db, "  miles davis ", "KIND OF BLUE", "SACD", "remaster");

        var item = Assert.Single(WishlistStore.LoadLive(db));
        Assert.Equal("Miles Davis", item.Artist);
        Assert.Equal("SACD", item.Format);
        Assert.Equal("remaster", item.Notes);
        Assert.Equal(1, TempFolder.Scalar(db, "SELECT count(*) FROM wishlist"));
    }

    [Fact]
    public void Deleting_keeps_the_row_marked_deleted_so_the_removal_can_sync()
    {
        using var tmp = new TempFolder();
        string db = tmp.File("wishlist.db");

        WishlistStore.AddOrRevive(db, "Bach", "Cello Suites", "CD", "");
        WishlistStore.SoftDelete(db, "Bach", "Cello Suites");

        Assert.Empty(WishlistStore.LoadLive(db));
        Assert.Equal(1, TempFolder.Scalar(db, "SELECT count(*) FROM wishlist WHERE Deleted = 1"));
    }

    [Fact]
    public void An_old_wishlist_without_sync_columns_is_upgraded()
    {
        using var tmp = new TempFolder();
        string db = tmp.File("wishlist.db");
        TempFolder.Execute(db, @"CREATE TABLE wishlist (WishID INTEGER PRIMARY KEY AUTOINCREMENT, Artist TEXT, Title TEXT NOT NULL,
                                                        Format TEXT, Notes TEXT, DateAdded TEXT)");
        TempFolder.Execute(db, "INSERT INTO wishlist (Artist, Title, Format, Notes, DateAdded) VALUES ('Brahms', 'Symphony 4', 'CD', '', '2024-05-01')");

        var item = Assert.Single(WishlistStore.LoadLive(db));

        Assert.Equal("Brahms", item.Artist);
        Assert.Equal(1, TempFolder.Scalar(db, "SELECT count(*) FROM wishlist WHERE Modified = '2024-05-01T00:00:00.000Z' AND Deleted = 0"));
    }

    [Fact]
    public void Merge_gives_both_files_every_target()
    {
        using var tmp = new TempFolder();
        string phone = tmp.File("phone.db"), desktop = tmp.File("desktop.db");
        CreateEmpty(phone); CreateEmpty(desktop);
        InsertRow(phone, "Miles Davis", "Kind of Blue", "2026-01-01T10:00:00.000Z", false);
        InsertRow(desktop, "Bill Evans", "Sunday at the Village Vanguard", "2026-01-02T10:00:00.000Z", false);

        int live = WishlistStore.Merge(phone, desktop);

        Assert.Equal(2, live);
        Assert.Equal(2, WishlistStore.LoadLive(phone).Count);
        Assert.Equal(2, WishlistStore.LoadLive(desktop).Count);
    }

    [Fact]
    public void Merge_keeps_the_newest_change_from_either_side()
    {
        using var tmp = new TempFolder();
        string phone = tmp.File("phone.db"), desktop = tmp.File("desktop.db");
        CreateEmpty(phone); CreateEmpty(desktop);
        InsertRow(phone, "Miles Davis", "Kind of Blue", "2026-01-01T10:00:00.000Z", false, notes: "old note");
        InsertRow(desktop, "Miles Davis", "Kind of Blue", "2026-01-05T10:00:00.000Z", false, notes: "new note");

        WishlistStore.Merge(phone, desktop);

        Assert.Equal("new note", Assert.Single(WishlistStore.LoadLive(phone)).Notes);
        Assert.Equal("new note", Assert.Single(WishlistStore.LoadLive(desktop)).Notes);
    }

    [Fact]
    public void Merge_spreads_a_newer_delete_to_the_other_file()
    {
        using var tmp = new TempFolder();
        string phone = tmp.File("phone.db"), desktop = tmp.File("desktop.db");
        CreateEmpty(phone); CreateEmpty(desktop);
        InsertRow(phone, "Miles Davis", "Kind of Blue", "2026-01-01T10:00:00.000Z", false);
        InsertRow(desktop, "Miles Davis", "Kind of Blue", "2026-01-02T10:00:00.000Z", true);

        Assert.Equal(0, WishlistStore.Merge(phone, desktop));
        Assert.Empty(WishlistStore.LoadLive(phone));
        Assert.Empty(WishlistStore.LoadLive(desktop));
    }

    [Fact]
    public void Merge_prefers_the_delete_when_both_changes_have_the_same_time()
    {
        using var tmp = new TempFolder();
        string phone = tmp.File("phone.db"), desktop = tmp.File("desktop.db");
        CreateEmpty(phone); CreateEmpty(desktop);
        InsertRow(phone, "Miles Davis", "Kind of Blue", "2026-01-01T10:00:00.000Z", true);
        InsertRow(desktop, "Miles Davis", "Kind of Blue", "2026-01-01T10:00:00.000Z", false);

        Assert.Equal(0, WishlistStore.Merge(phone, desktop));
        Assert.Empty(WishlistStore.LoadLive(desktop));
    }

    [Fact]
    public void Merge_removes_duplicate_rows_of_the_same_target()
    {
        using var tmp = new TempFolder();
        string phone = tmp.File("phone.db"), desktop = tmp.File("desktop.db");
        CreateEmpty(phone); CreateEmpty(desktop);
        InsertRow(phone, "Miles Davis", "Kind of Blue", "2026-01-01T10:00:00.000Z", false);
        InsertRow(phone, "miles davis", "kind of blue ", "2026-01-02T10:00:00.000Z", false);

        WishlistStore.Merge(phone, desktop);

        Assert.Equal(1, TempFolder.Scalar(phone, "SELECT count(*) FROM wishlist"));
        Assert.Equal(1, TempFolder.Scalar(desktop, "SELECT count(*) FROM wishlist"));
    }

    [Fact]
    public void Merging_twice_changes_nothing_more()
    {
        using var tmp = new TempFolder();
        string phone = tmp.File("phone.db"), desktop = tmp.File("desktop.db");
        CreateEmpty(phone); CreateEmpty(desktop);
        InsertRow(phone, "Miles Davis", "Kind of Blue", "2026-01-01T10:00:00.000Z", false);
        InsertRow(desktop, "Bill Evans", "Portrait in Jazz", "2026-01-02T10:00:00.000Z", true);

        WishlistStore.Merge(phone, desktop);
        var first = WishlistStore.LoadLive(phone).Select(i => i.Title).ToList();
        WishlistStore.Merge(phone, desktop);

        Assert.Equal(first, WishlistStore.LoadLive(phone).Select(i => i.Title).ToList());
        Assert.Equal(2, TempFolder.Scalar(phone, "SELECT count(*) FROM wishlist"));
    }
}
