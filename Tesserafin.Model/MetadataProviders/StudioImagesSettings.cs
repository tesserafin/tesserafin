namespace Tesserafin.Model.MetadataProviders;

/// <summary>
/// The settings of the studio images.
/// </summary>
public class StudioImagesSettings
{
    /// <summary>
    /// The address of the default repository.
    /// </summary>
    public const string DefaultRepositoryUrl = "https://raw.githubusercontent.com/jellyfin/emby-artwork/master/studios";

    private string _repositoryUrl = DefaultRepositoryUrl;

    /// <summary>
    /// Gets or sets the address of the repository of images.
    /// </summary>
    public string RepositoryUrl
    {
        get => _repositoryUrl;
        set => _repositoryUrl = string.IsNullOrWhiteSpace(value) ? DefaultRepositoryUrl : value.TrimEnd('/');
    }
}
