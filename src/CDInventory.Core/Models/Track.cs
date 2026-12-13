namespace CDInventory.Core.Models;

// One track of an album (a row of the tracks table). Position is Discogs' label for it, such as "3"
// or "2-10" on a multi-disc set.
//
// Part of the desktop's JSON export format, like Album: keep the names and their order.
public class Track
{
    public string TrackTitle { get; set; } = "";
    public string Duration { get; set; } = "";
    public string Position { get; set; } = "";
}
