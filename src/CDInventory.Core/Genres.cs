using System;
using System.Collections.Generic;

namespace CDInventory.Core;

// An album's Genre holds all its Discogs genres joined by ", " (for example "Classical, Stage & Screen").
public static class Genres
{
    // Discogs genres that contain ", " in their own name, so they mustn't be split apart
    private static readonly string[] GenresWithCommas = { "Folk, World, & Country" };

    // Splits a stored Genre value ("Classical, Stage & Screen") into its individual genres
    public static IEnumerable<string> Split(string genres)
    {
        foreach (var name in GenresWithCommas)
        {
            if (genres.Contains(name, StringComparison.OrdinalIgnoreCase))
            {
                yield return name;
                genres = genres.Replace(name, "", StringComparison.OrdinalIgnoreCase);
            }
        }

        foreach (var part in genres.Split(','))
        {
            var genre = part.Trim();
            if (genre.Length > 0) yield return genre;
        }
    }

    // The SQL LIKE pattern that matches an album containing this genre, for use against
    // (', ' || Genre || ', '). Wrapping both sides in ", " keeps "Pop" from matching inside another genre's name.
    public static string LikePattern(string genre) => $"%, {genre}, %";
}
