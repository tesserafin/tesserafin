using System.Collections.Generic;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Entities.Audio;
using Tesserafin.Controller.Providers;
using Tesserafin.Model.Entities;

namespace Tesserafin.Providers.Plugins.MusicBrainz;

/// <summary>
/// External album URLs for MusicBrainz.
/// </summary>
public class MusicBrainzAlbumExternalUrlProvider : IExternalUrlProvider
{
    private readonly IMetadataProviderSettings _settings;

    /// <summary>
    /// Initializes a new instance of the <see cref="MusicBrainzAlbumExternalUrlProvider"/> class.
    /// </summary>
    /// <param name="settings">The settings of the metadata providers.</param>
    public MusicBrainzAlbumExternalUrlProvider(IMetadataProviderSettings settings)
    {
        _settings = settings;
    }

    /// <inheritdoc/>
    public string Name => "MusicBrainz Album";

    /// <inheritdoc/>
    public IEnumerable<string> GetExternalUrls(BaseItem item)
    {
        if (item is MusicAlbum)
        {
            if (item.TryGetProviderId(MetadataProvider.MusicBrainzAlbum, out var externalId))
            {
                yield return _settings.Current.MusicBrainz.Server + $"/release/{externalId}";
            }
        }
    }
}
