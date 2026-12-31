using Tesserafin.Data.Enums;

namespace Tesserafin.Data;

/// <summary>
/// Extensions of <see cref="ContentPackMedia"/>.
/// </summary>
public static class ContentPackMediaExtensions
{
    /// <summary>
    /// Gets the kind of item that a pack which fills itself holds.
    /// </summary>
    /// <param name="media">What the pack is for.</param>
    /// <returns>The kind of item, or <see langword="null"/> when the pack is for anything.</returns>
    public static BaseItemKind? ToItemKind(this ContentPackMedia media)
        => media switch
        {
            ContentPackMedia.Movies => BaseItemKind.Movie,
            ContentPackMedia.Series => BaseItemKind.Series,
            ContentPackMedia.Music => BaseItemKind.MusicAlbum,
            ContentPackMedia.Photos => BaseItemKind.Photo,
            ContentPackMedia.Books => BaseItemKind.Book,
            _ => null
        };
}
