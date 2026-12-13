using System;
using CDInventory.Core.Data;
using CDInventory.Core.Models;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using System.IO;
using System.Collections.ObjectModel;

namespace MobileCDInventory.ViewModels;

public partial class MainViewModel : ViewModelBase
{
    [ObservableProperty]
    private string _statusMessage = "Ready to load database.";

    [ObservableProperty]
    private string _searchQuery = "";

    [ObservableProperty]
    private string _selectedGenre = "All Genres";

    [ObservableProperty]
    private bool _sortByYear = false;

    [ObservableProperty]
    private string _sortButtonText = "Sort: Artist";

    [ObservableProperty]
    private bool _isShowingTracks = false;

    [ObservableProperty]
    private Album? _selectedAlbum;

    // These trigger automatically whenever the user types or selects a new dropdown item!
    partial void OnSearchQueryChanged(string value) => LoadDataFromDB();
    partial void OnSelectedGenreChanged(string value) => LoadDataFromDB();

    public ObservableCollection<Track> CurrentAlbumTracks { get; } = new();

    // Lists to hold the data for binding to the UI
    public ObservableCollection<Album> Albums { get; } = new();
    public ObservableCollection<string> Genres { get; } = new();

    public ObservableCollection<WishlistItem> Wishlist { get; } = new();

    [ObservableProperty] private string _wishArtist = "";
    [ObservableProperty] private string _wishTitle = "";
    [ObservableProperty] private string _wishFormat = "CD";
    [ObservableProperty] private string _wishNotes = "";

    // The phone's synced copy of the library; null until there is one
    private LibraryDatabase? _library;

    // The phone's own copy of inventory.db. "Sync DB" copies the OneDrive file here.
    public static string LocalInventoryPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "inventory.db");

    // The phone's own wishlist.db. "Sync Wish List" merges it with the OneDrive copy.
    public static string LocalWishlistPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "wishlist.db");

    public MainViewModel()
    {
        LoadWishlistFromDB();

        // Open the copy saved by the last sync, so the library is there at launch even with no signal in a store
        if (File.Exists(LocalInventoryPath))
        {
            ConnectToDatabase(LocalInventoryPath);
            if (Albums.Count > 0)
            {
                var synced = File.GetLastWriteTime(LocalInventoryPath);
                StatusMessage = $"Showing {Albums.Count} Albums (synced {synced:MMM d, yyyy})";
            }
        }
    }

    public void ConnectToDatabase(string secureDbPath)
    {
        try
        {
            // The phone only reads its copy of the library
            _library = LibraryDatabase.OpenReadOnly(secureDbPath);

            // Load the data into lists
            LoadDataFromDB();
            LoadGenres();
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error: {ex.Message}";
        }
    }

    private void LoadDataFromDB()
    {
        if (_library == null) return;

        try
        {
            Albums.Clear();

            string? genre = SelectedGenre == "All Genres" ? null : SelectedGenre;
            foreach (var album in _library.SearchAlbums(SearchQuery, genre, SortByYear))
                Albums.Add(album);

            // Update the status message with the count of albums loaded
            StatusMessage = $"Showing {Albums.Count} Albums";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error loading data: {ex.Message}";
        }
    }

    // This triggers automatically when you tap an album in the list
    partial void OnSelectedAlbumChanged(Album? value)
    {
        if (value != null)
        {
            LoadTracksForSelectedAlbum(value.UPC);
            IsShowingTracks = true;
        }
    }

    public void CloseTracks()
    {
        IsShowingTracks = false;
        SelectedAlbum = null; // Reset selection so you can tap the same album again
    }

    private void LoadTracksForSelectedAlbum(string upc)
    {
        CurrentAlbumTracks.Clear();

        if (_library == null) return;

        try
        {
            // In the order Discogs listed them, so multi-disc sets read disc 1 then disc 2
            foreach (var track in _library.GetTracks(upc))
                CurrentAlbumTracks.Add(track);
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error loading tracks: {ex.Message}";
        }
    }

    private void LoadGenres()
    {
        if (_library == null) return;

        try
        {
            // Each album's Genre can hold several genres ("Classical, Stage & Screen"); list each one once
            Genres.Clear();
            Genres.Add("All Genres");
            foreach (var g in _library.GetGenres())
                Genres.Add(g);

            // Set the default selection
            SelectedGenre = "All Genres";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Genre Load Error: {ex.Message}";
        }
    }

    public void CloseConnection()
    {
        // Tells SQLite to let go of the database file so it can be replaced or deleted
        LibraryDatabase.ReleaseFiles();
        _library = null;
    }
     
    public void ToggleSort()
    {
        SortByYear = !SortByYear;
        
        // Update the button label
        SortButtonText = SortByYear ? "Sort: Year" : "Sort: Artist";
        
        // Refresh the list with the new order
        LoadDataFromDB();
    }

    // WISHLIST METHODS (storage and OneDrive merge live in WishlistStore)
    public void LoadWishlistFromDB()
    {
        if (!File.Exists(LocalWishlistPath)) return;

        try
        {
            Wishlist.Clear();
            foreach (var item in WishlistStore.LoadLive(LocalWishlistPath))
                Wishlist.Add(item);
        }
        catch(Exception ex)
        {
            StatusMessage = $"Error loading Wish List: {ex.Message}";
        }
    }

    [RelayCommand]
    private void SaveWish()
    {
        if (string.IsNullOrWhiteSpace(WishTitle))
        {
            StatusMessage = "Wishlist: Title cannot be empty.";
            return;
        }
        try
        {
            WishlistStore.AddOrRevive(LocalWishlistPath, WishArtist ?? "", WishTitle, WishFormat ?? "", WishNotes ?? "");

            // Clear input fields upon successful save
            WishArtist = "";
            WishTitle = "";
            WishFormat = "CD";
            WishNotes = "";

            StatusMessage = "Saved. Tap Sync to send it to the desktop.";
            LoadWishlistFromDB(); // Refresh the wish list display            
        }
        catch(Exception ex)
        {
            StatusMessage = $"Error saving to Wish List: {ex.Message}";
        }
    }

    [RelayCommand]
    private void DeleteWish(WishlistItem item)
    {
        if (item == null) return;

        try
        {
            // Soft delete, matched on Artist + Title, so the removal can be synced to the desktop
            WishlistStore.SoftDelete(LocalWishlistPath, item.Artist, item.Title);

            StatusMessage = "Wish List item deleted successfully.";
            LoadWishlistFromDB(); // Refresh the wish list display
        }
        catch(Exception ex)
        {
            StatusMessage = $"Error deleting from Wish List: {ex.Message}";
        }    
    }
}
