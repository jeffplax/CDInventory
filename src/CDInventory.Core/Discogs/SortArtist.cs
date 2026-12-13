using System.Text.RegularExpressions;

namespace CDInventory.Core.Discogs;

// Builds the Sort Artist stored with each album, so the library sorts the way a record shop files CDs.
public static class SortArtist
{
    // Drops a Discogs disambiguation suffix such as " (2)" and moves a leading "The", "A" or "An" to the end:
    // "The Beatles" -> "Beatles, The".
    public static string From(string artistName)
    {
        if (string.IsNullOrWhiteSpace(artistName)) return "";
        string cleanName = Regex.Replace(artistName, @"\s\(\d+\)$", "").Trim();
        string lowerName = cleanName.ToLower();
        if (lowerName.StartsWith("the ")) return cleanName.Substring(4) + ", The";
        if (lowerName.StartsWith("a ")) return cleanName.Substring(2) + ", A";
        if (lowerName.StartsWith("an ")) return cleanName.Substring(3) + ", An";
        return cleanName;
    }
}
