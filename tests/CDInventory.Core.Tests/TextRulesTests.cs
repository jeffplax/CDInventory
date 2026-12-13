using System.Linq;
using System.Text.Json;
using CDInventory.Core.Discogs;
using Xunit;

namespace CDInventory.Core.Tests;

public class SortArtistTests
{
    [Theory]
    [InlineData("The Beatles", "Beatles, The")]
    [InlineData("A Flock of Seagulls", "Flock of Seagulls, A")]
    [InlineData("An Pierlé", "Pierlé, An")]
    [InlineData("Prince (2)", "Prince")]
    [InlineData("The The (3)", "The, The")]
    [InlineData("Theatre of Tragedy", "Theatre of Tragedy")]
    [InlineData("Coldplay", "Coldplay")]
    [InlineData("", "")]
    [InlineData("   ", "")]
    // Today's rule doesn't put personal names surname-first; this documents that (a later improvement)
    [InlineData("Ludwig van Beethoven", "Ludwig van Beethoven")]
    public void Builds_the_name_used_for_sorting(string artist, string expected)
    {
        Assert.Equal(expected, SortArtist.From(artist));
    }
}

public class GenresTests
{
    [Theory]
    [InlineData("Classical", new[] { "Classical" })]
    [InlineData("Classical, Stage & Screen", new[] { "Classical", "Stage & Screen" })]
    [InlineData("Funk / Soul, Pop", new[] { "Funk / Soul", "Pop" })]
    [InlineData("Folk, World, & Country", new[] { "Folk, World, & Country" })]
    [InlineData("Rock, Folk, World, & Country, Pop", new[] { "Folk, World, & Country", "Rock", "Pop" })]
    [InlineData("", new string[0])]
    public void Splits_a_stored_genre_list_into_genres(string stored, string[] expected)
    {
        Assert.Equal(expected, Genres.Split(stored).ToArray());
    }

    [Fact]
    public void Like_pattern_is_bounded_by_separators()
    {
        Assert.Equal("%, Pop, %", Genres.LikePattern("Pop"));
    }
}

public class DiscogsMappingTests
{
    private const string Release = """
    {
      "title": "Kind of Blue",
      "year": 1959,
      "artists": [ { "name": "Miles Davis (2)" }, { "name": "John Coltrane" } ],
      "formats": [ { "name": "CD" }, { "name": "Vinyl" } ],
      "labels": [ { "name": "Columbia" } ],
      "genres": [ "Jazz" ],
      "styles": [ "Modal", "Hard Bop" ],
      "tracklist": [
        { "position": "1", "title": "So What", "duration": "9:22" },
        { "position": "2", "title": "Freddie Freeloader", "duration": "" },
        { "position": "3", "title": "Blue in Green" }
      ]
    }
    """;

    [Fact]
    public void Maps_a_Discogs_release_to_an_album()
    {
        using var doc = JsonDocument.Parse(Release);

        var album = DiscogsService.MapRelease(doc.RootElement, "074646093523");

        Assert.Equal("074646093523", album.UPC);
        Assert.Equal("Kind of Blue", album.Title);
        Assert.Equal("1959", album.Year);
        Assert.Equal("Miles Davis (2)", album.Artist);   // first credited artist, as Discogs names it
        Assert.Equal("Miles Davis", album.SortArtist);   // without the disambiguation suffix
        Assert.Equal("CD", album.Format);
        Assert.Equal("Columbia", album.Label);
        Assert.Equal("Jazz", album.Genre);
        Assert.Equal("Modal, Hard Bop", album.Styles);
        Assert.Equal(new[] { "1", "2", "3" }, album.Tracks.Select(t => t.Position));
        Assert.Equal("Blue in Green", album.Tracks[2].TrackTitle);
        Assert.Equal("", album.Tracks[2].Duration);
    }

    [Fact]
    public void Missing_fields_become_empty()
    {
        using var doc = JsonDocument.Parse("""{ "title": "Untitled" }""");

        var album = DiscogsService.MapRelease(doc.RootElement, "1");

        Assert.Equal("", album.Year);
        Assert.Equal("", album.Artist);
        Assert.Empty(album.Tracks);
    }
}
