using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CDInventory.Core.Data;
using CDInventory.Core.Discogs;
using CDInventory.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AvaloniaCDInventory;

public partial class MainWindowViewModel : ObservableObject
{
    private readonly DiscogsService _discogs = new();

    // The library (inventory.db) and the wishlist.db next to it; null/empty until Connect DB is used
    private LibraryDatabase? _libraryDb;
    private string _wishlistPath = string.Empty;

    // Every album in the database, loaded once. Searching filters this list in memory instead of
    // re-reading the database (including every track) on each keystroke.
    private readonly List<Album> _library = new();

    // The albums currently shown in the grid (the library, filtered by the search box).
    // Replaced as a whole on each search so the grid refreshes once rather than once per album.
    [ObservableProperty] private ObservableCollection<Album> _allAlbums = new();

    public ObservableCollection<WishlistItem> WishlistItems { get; } = new();

    // Bound to the DataGrid's SelectedItem. The view scrolls to it whenever it changes.
    [ObservableProperty] private Album? _selectedAlbum;

    [ObservableProperty] private string _statusText = "DB not connected.";
    [ObservableProperty] private string _albumCountText = "0 Albums";

    // Wishlist UI Bindings
    [ObservableProperty] private string _wishArtist = "";
    [ObservableProperty] private string _wishTitle = "";
    [ObservableProperty] private string _wishFormat = "CD";
    [ObservableProperty] private string _wishNotes = "";

    // Search & Filter Bindings
    [ObservableProperty] private string _searchQuery = "";
    [ObservableProperty] private string _selectedFilter = "All";
    [ObservableProperty] private string _manualEntryText = "";

    // Called automatically when search text or filter changes!
    partial void OnSearchQueryChanged(string value) => ApplyFilter();
    partial void OnSelectedFilterChanged(string value) => ApplyFilter();

    public void InitializeConnections(string dbPath, string wishlistPath)
    {
        _libraryDb = LibraryDatabase.OpenForEditing(dbPath);
        _wishlistPath = wishlistPath;

        LoadWishlist();
        LoadMasterLibrary();
    }

    [RelayCommand]
    public void LoadMasterLibrary()
    {
        if (_libraryDb == null) return;

        try
        {
            var loaded = _libraryDb.LoadAllWithTracks();
            _library.Clear();
            _library.AddRange(loaded);
            ApplyFilter();
        }
        catch (Exception ex)
        {
            StatusText = $"Database Error: {ex.Message}";
        }
    }

    // Shows the albums matching the search box. Same rules as the old SQL LIKE search: a case-insensitive
    // "contains" on the chosen column, or on Artist, Title and Genre when the filter is "All".
    private void ApplyFilter()
    {
        // Remember the selection so a reload or a new search doesn't throw the user back to the top of the grid
        string? selectedUpc = SelectedAlbum?.UPC;

        string query = (SearchQuery ?? "").Trim();
        IEnumerable<Album> matches = _library;

        if (query.Length > 0)
        {
            Func<Album, IEnumerable<string>> fields = SelectedFilter switch
            {
                "Artist" => a => new[] { a.Artist },
                "Title" => a => new[] { a.Title },
                "Year" => a => new[] { a.Year },
                "Format" => a => new[] { a.Format },
                "Label" => a => new[] { a.Label },
                "Genre" => a => new[] { a.Genre },
                _ => a => new[] { a.Artist, a.Title, a.Genre }
            };
            matches = _library.Where(a => fields(a).Any(f => f.Contains(query, StringComparison.OrdinalIgnoreCase)));
        }

        AllAlbums = new ObservableCollection<Album>(matches);
        UpdateAlbumCount();
        SelectedAlbum = AllAlbums.FirstOrDefault(a => a.UPC == selectedUpc);
    }

    private void UpdateAlbumCount()
    {
        AlbumCountText = AllAlbums.Count == _library.Count
            ? $"{_library.Count} Albums"
            : $"{AllAlbums.Count} of {_library.Count} Albums";
    }

    // =====================
    // Wishlist
    // =====================
    // wishlist.db is shared with the phone app, which merges it row-by-row (see WishlistStore in
    // CDInventory.Core). To make that merge possible, rows are never hard-deleted: a delete sets Deleted = 1
    // and every change stamps Modified (UTC), so the newest version of an Artist + Title wins.

    [RelayCommand]
    public void LoadWishlist()
    {
        if (string.IsNullOrEmpty(_wishlistPath)) return;

        try
        {
            WishlistItems.Clear();
            foreach (var item in WishlistStore.LoadLive(_wishlistPath))
                WishlistItems.Add(item);
        }
        catch (Exception ex)
        {
            StatusText = $"Error loading wishlist: {ex.Message}";
        }
    }

    [RelayCommand]
    private void SaveWish()
    {
        if (string.IsNullOrEmpty(_wishlistPath))
        {
            StatusText = "Error: Connect to the Master Library DB first.";
            return;
        }

        if (string.IsNullOrWhiteSpace(WishTitle))
        {
            StatusText = "Error: Wishlist Title is required.";
            return;
        }
        try
        {
            WishlistStore.AddOrRevive(_wishlistPath, WishArtist ?? "", WishTitle, WishFormat ?? "", WishNotes ?? "");

            WishArtist = ""; WishTitle = ""; WishFormat = "CD"; WishNotes = "";
            StatusText = "Target added to Wish List.";
            LoadWishlist();
        }
        catch (Exception ex)
        {
            StatusText = $"Error saving to wishlist: {ex.Message}";
        }
    }

    [RelayCommand]
    public void DeleteWishlistItem(WishlistItem item)
    {
        if (item == null || string.IsNullOrEmpty(_wishlistPath)) return;
        try
        {
            // Matched on Artist + Title rather than WishID: IDs are local to each copy of the file
            WishlistStore.SoftDelete(_wishlistPath, item.Artist, item.Title);

            WishlistItems.Remove(item);
            StatusText = $"Deleted target: {item.Title}";
        }
        catch (Exception ex) { StatusText = $"Error deleting wishlist item: {ex.Message}"; }
    }

    // =====================
    // Master Library edits
    // =====================

    [RelayCommand]
    public void DeleteAlbum(Album album)
    {
        if (album == null || _libraryDb == null) return;
        try
        {
            _libraryDb.DeleteAlbum(album.UPC);

            _library.Remove(album);
            AllAlbums.Remove(album);
            UpdateAlbumCount();
            StatusText = $"Deleted: {album.Title}";
        }
        catch (Exception ex) { StatusText = $"Error deleting album: {ex.Message}"; }
    }

    [RelayCommand]
    public async Task SearchManualEntryAsync()
    {
        if (!string.IsNullOrWhiteSpace(ManualEntryText))
        {
            await ProcessBarcodeAsync(ManualEntryText.Trim());
            ManualEntryText = ""; // Clear the text box after searching
        }
    }

    public void UpdateAlbum(Album album)
    {
         if (album == null || _libraryDb == null) return;
         try
         {
             _libraryDb.UpdateAlbum(album);

             StatusText = $"Saved edit: {album.Title}";
         }
         catch (Exception ex)
         {
             StatusText = $"Failed to save edit: {ex.Message}";
             LoadMasterLibrary();
         }
    }

    public async Task ProcessBarcodeAsync(string input)
    {
        if (_libraryDb == null)
        {
            StatusText = "Error: Connect to the database first!";
            return;
        }

        StatusText = $"Searching Discogs for {input}...";

        Album? album;
        try
        {
            // 1. Try Barcode First
            album = await _discogs.SearchAlbumByBarcodeAsync(input);

            // 2. Fallback to Catalog ID if Barcode fails
            if (album == null)
            {
                StatusText = $"Barcode not found. Trying Catalog ID for {input}...";
                album = await _discogs.SearchAlbumByCatalogIdAsync(input);
            }
        }
        catch (Exception ex)
        {
            StatusText = $"⚠️ Discogs Error: {ex.Message}";
            return;
        }

        // 3. Final failure check
        if (album == null)
        {
            StatusText = $"❌ '{input}' not found on Discogs.";
            return;
        }

        // 4. Save to SQLite (album and tracks together, so a failure can't leave half a CD behind)
        try
        {
            _libraryDb.AddAlbum(album);

            // Shown even if it doesn't match the current search, so the new CD is always visible
            _library.Add(album);
            AllAlbums.Add(album);
            UpdateAlbumCount();
            SelectedAlbum = album; // the view scrolls to it, ready for any editing
            StatusText = $"✅ Saved: {album.Artist} - {album.Title}";
        }
        catch (DuplicateAlbumException)
        {
            SelectedAlbum = AllAlbums.FirstOrDefault(a => a.UPC == album.UPC);
            StatusText = $"⚠️ Duplicate! '{input}' is already in the database.";
        }
        catch (Exception ex)
        {
            StatusText = $"⚠️ Database Error: {ex.Message}";
        }
    }
}
