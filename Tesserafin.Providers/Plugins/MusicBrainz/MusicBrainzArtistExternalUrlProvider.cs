using System.Collections.Generic;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Entities.Audio;
using Tesserafin.Controller.Providers;
using Tesserafin.Model.Entities;

namespace Tesserafin.Providers.Plugins.MusicBrainz;

/// <summary>
/// External artist URLs for MusicBrainz.
/// </summary>
public class MusicBrainzArtistExternalUrlProvider : IExternalUrlProvider
{
    private readonly IMetadataProviderSettings _settings;

    /// <summary>
    /// Initializes a new instance of the <see cref="MusicBrainzArtistExternalUrlProvider"/> class.
    /// </summary>
    /// <param name="settings">The settings of the metadata providers.</param>
    public MusicBrainzArtistExternalUrlProvider(IMetadataProviderSettings settings)
    {
        _settings = settings;
    }

    /// <inheritdoc/>
    public string Name => "MusicBrainz Artist";

    /// <inheritdoc/>
    public IEnumerable<string> GetExternalUrls(BaseItem item)
    {
        if (item.TryGetProviderId(MetadataProvider.MusicBrainzArtist, out var externalId))
        {
            switch (item)
            {
                case MusicArtist:
                case Person:
                    yield return _settings.Current.MusicBrainz.Server + $"/artist/{externalId}";

                    break;
            }
        }
    }
}
