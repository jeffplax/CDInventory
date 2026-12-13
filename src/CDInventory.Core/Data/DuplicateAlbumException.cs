using System;

namespace CDInventory.Core.Data;

// Thrown when an album is added whose UPC is already in the library. Nothing is written in that case.
public class DuplicateAlbumException : Exception
{
    public string UPC { get; }

    public DuplicateAlbumException(string upc, Exception inner)
        : base($"'{upc}' is already in the database.", inner)
    {
        UPC = upc;
    }
}
