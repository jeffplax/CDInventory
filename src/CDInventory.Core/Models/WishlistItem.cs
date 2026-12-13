namespace CDInventory.Core.Models;

// A live wishlist target, as both apps show it. WishID is local to each copy of wishlist.db; the same
// target is matched across devices by Artist + Title (see WishlistStore).
public class WishlistItem
{
    public int WishID { get; set; }
    public string Artist { get; set; } = "";
    public string Title { get; set; } = "";
    public string Format { get; set; } = "";
    public string Notes { get; set; } = "";
    public string DateAdded { get; set; } = "";
}
