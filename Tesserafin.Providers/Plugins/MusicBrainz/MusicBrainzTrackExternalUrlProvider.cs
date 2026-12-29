using System.Collections.Generic;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Entities.Audio;
using Tesserafin.Controller.Providers;
using Tesserafin.Model.Entities;

namespace Tesserafin.Providers.Plugins.MusicBrainz;

/// <summary>
/// External track URLs for MusicBrainz.
/// </summary>
public class MusicBrainzTrackExternalUrlProvider : IExternalUrlProvider
{
    private readonly IMetadataProviderSettings _settings;

    /// <summary>
    /// Initializes a new instance of the <see cref="MusicBrainzTrackExternalUrlProvider"/> class.
    /// </summary>
    /// <param name="settings">The settings of the metadata providers.</param>
    public MusicBrainzTrackExternalUrlProvider(IMetadataProviderSettings settings)
    {
        _settings = settings;
    }

    /// <inheritdoc/>
    public string Name => "MusicBrainz Track";

    /// <inheritdoc/>
    public IEnumerable<string> GetExternalUrls(BaseItem item)
    {
        if (item is Audio)
        {
            if (item.TryGetProviderId(MetadataProvider.MusicBrainzTrack, out var externalId))
            {
                yield return _settings.Current.MusicBrainz.Server + $"/track/{externalId}";
            }
        }
    }
}
