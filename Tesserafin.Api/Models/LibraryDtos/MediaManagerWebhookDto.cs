namespace Tesserafin.Api.Models.LibraryDtos;

/// <summary>
/// What Sonarr, Radarr, Lidarr and their like send to a webhook. They say much more: only the folder that
/// changed matters here.
/// </summary>
public class MediaManagerWebhookDto
{
    /// <summary>
    /// Gets or sets what happened, such as "Download", "Rename" or "SeriesDelete".
    /// </summary>
    public string? EventType { get; set; }

    /// <summary>
    /// Gets or sets the series, for Sonarr.
    /// </summary>
    public MediaManagerFolderDto? Series { get; set; }

    /// <summary>
    /// Gets or sets the film, for Radarr.
    /// </summary>
    public MediaManagerFolderDto? Movie { get; set; }

    /// <summary>
    /// Gets or sets the artist, for Lidarr.
    /// </summary>
    public MediaManagerFolderDto? Artist { get; set; }

    /// <summary>
    /// Gets or sets the author, for the managers of books.
    /// </summary>
    public MediaManagerFolderDto? Author { get; set; }
}
