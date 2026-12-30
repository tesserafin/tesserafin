namespace Tesserafin.Model.Configuration;

/// <summary>
/// What an administrator chooses for a library. Everything else is decided by the server.
/// </summary>
public class LibraryOptions
{
    /// <summary>
    /// Gets or sets the folders of the library.
    /// </summary>
    public MediaPathInfo[] PathInfos { get; set; } = [];

    /// <summary>
    /// Gets or sets the language of the titles and the descriptions, or <c>null</c> for the language of the server.
    /// </summary>
    public string? PreferredMetadataLanguage { get; set; }

    /// <summary>
    /// Gets or sets the languages of the subtitles to download, or <c>null</c> to download none.
    /// </summary>
    public string[]? SubtitleDownloadLanguages { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the server makes the images shown on the timeline and for the chapters.
    /// </summary>
    public bool CreatePreviews { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether titles, images, subtitles and lyrics are looked up in
    /// the online sources.
    /// </summary>
    public bool UseOnlineSources { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether the descriptions are written in NFO files next to the media.
    /// </summary>
    public bool SaveNfo { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether images, subtitles, lyrics and previews are saved next to the media.
    /// </summary>
    public bool SaveWithMedia { get; set; }
}
