namespace Tesserafin.Model.MetadataProviders;

/// <summary>
/// The settings of TMDb.
/// </summary>
public class TmdbSettings
{
    /// <summary>
    /// Gets or sets the API key. Tesserafin has none of its own: without one, TMDb is not used.
    /// </summary>
    public string ApiKey { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether include adult content when searching with TMDb.
    /// </summary>
    public bool IncludeAdult { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the tags of series are left out.
    /// </summary>
    public bool ExcludeTagsSeries { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the tags of movies are left out.
    /// </summary>
    public bool ExcludeTagsMovies { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether season name should be imported from TMDb.
    /// </summary>
    public bool ImportSeasonName { get; set; }

    /// <summary>
    /// Gets or sets a value indicating the maximum number of cast members to fetch for an item.
    /// </summary>
    public int MaxCastMembers { get; set; } = 15;

    /// <summary>
    /// Gets or sets a value indicating the maximum number of crew members to fetch for an item.
    /// </summary>
    public int MaxCrewMembers { get; set; } = 15;

    /// <summary>
    /// Gets or sets a value indicating whether to hide cast members without profile images.
    /// </summary>
    public bool HideMissingCastMembers { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether to hide crew members without profile images.
    /// </summary>
    public bool HideMissingCrewMembers { get; set; }

    /// <summary>
    /// Gets or sets a value indicating the poster image size to fetch.
    /// </summary>
    public string? PosterSize { get; set; }

    /// <summary>
    /// Gets or sets a value indicating the backdrop image size to fetch.
    /// </summary>
    public string? BackdropSize { get; set; }

    /// <summary>
    /// Gets or sets a value indicating the logo image size to fetch.
    /// </summary>
    public string? LogoSize { get; set; }

    /// <summary>
    /// Gets or sets a value indicating the profile image size to fetch.
    /// </summary>
    public string? ProfileSize { get; set; }

    /// <summary>
    /// Gets or sets a value indicating the still image size to fetch.
    /// </summary>
    public string? StillSize { get; set; }

    /// <summary>
    /// Gets or sets the cache duration in days for similar item results. A value of 0 disables caching.
    /// </summary>
    public int SimilarItemsCacheDays { get; set; } = 7;
}
