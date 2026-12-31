namespace Tesserafin.Api.Models.LibraryDtos;

/// <summary>
/// The folder of a series, a film, an artist or an author, as the application that manages it knows it.
/// </summary>
public class MediaManagerFolderDto
{
    /// <summary>
    /// Gets or sets the folder.
    /// </summary>
    public string? Path { get; set; }

    /// <summary>
    /// Gets or sets the folder, as Radarr calls it.
    /// </summary>
    public string? FolderPath { get; set; }
}
