using System.Collections.ObjectModel;

namespace CDInventory.Core.Models;

// One CD in the library (a row of the albums table). UPC is the key; for CDs added by catalog number
// it holds that number instead.
//
// The desktop's JSON export serializes this class as-is, so the property names and their order are part
// of that file format: change them only on purpose.
public class Album
{
    public string UPC { get; set; } = "";
    public string Artist { get; set; } = "";
    public string SortArtist { get; set; } = "";
    public string Title { get; set; } = "";
    public string Year { get; set; } = "";
    public string Format { get; set; } = "";
    public string Label { get; set; } = "";
    public string Genre { get; set; } = "";
    public string Styles { get; set; } = "";

    // Filled when the album is loaded with its tracks (desktop) or looked up on Discogs; empty otherwise
    public ObservableCollection<Track> Tracks { get; set; } = new();
}
