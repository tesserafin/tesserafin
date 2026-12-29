using System.Collections.Generic;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Entities.Audio;
using Tesserafin.Controller.Providers;
using Tesserafin.Model.Entities;

namespace Tesserafin.Providers.Plugins.MusicBrainz;

/// <summary>
/// External release group URLs for MusicBrainz.
/// </summary>
public class MusicBrainzReleaseGroupExternalUrlProvider : IExternalUrlProvider
{
    private readonly IMetadataProviderSettings _settings;

    /// <summary>
    /// Initializes a new instance of the <see cref="MusicBrainzReleaseGroupExternalUrlProvider"/> class.
    /// </summary>
    /// <param name="settings">The settings of the metadata providers.</param>
    public MusicBrainzReleaseGroupExternalUrlProvider(IMetadataProviderSettings settings)
    {
        _settings = settings;
    }

    /// <inheritdoc/>
    public string Name => "MusicBrainz Release Group";

    /// <inheritdoc/>
    public IEnumerable<string> GetExternalUrls(BaseItem item)
    {
        if (item is MusicAlbum)
        {
            if (item.TryGetProviderId(MetadataProvider.MusicBrainzReleaseGroup, out var externalId))
            {
                yield return _settings.Current.MusicBrainz.Server + $"/release-group/{externalId}";
            }
        }
    }
}
