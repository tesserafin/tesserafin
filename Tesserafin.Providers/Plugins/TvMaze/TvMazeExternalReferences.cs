using System.Collections.Generic;
using System.Globalization;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Entities.TV;
using Tesserafin.Controller.Providers;
using Tesserafin.Model.Entities;
using Tesserafin.Model.Providers;

namespace Tesserafin.Providers.Plugins.TvMaze;

/// <summary>
/// Provides the TVmaze catalogue ID and attribution links for series and episodes.
/// </summary>
public sealed class TvMazeExternalReferences : IExternalId, IExternalUrlProvider
{
    /// <inheritdoc />
    public string Name => TvMazeClient.ProviderName;

    /// <inheritdoc />
    public string ProviderName => Name;

    /// <inheritdoc />
    public string Key => MetadataProvider.TvMaze.ToString();

    /// <inheritdoc />
    public ExternalIdMediaType? Type => null;

    /// <inheritdoc />
    public bool Supports(IHasProviderIds item) => item is Series or Episode;

    /// <inheritdoc />
    public IEnumerable<string> GetExternalUrls(BaseItem item)
    {
        var id = TvMazeShowIds.ParseNumber(item.GetProviderId(MetadataProvider.TvMaze));
        if (id.HasValue && Supports(item))
        {
            var type = item is Series ? "shows" : "episodes";
            yield return "https://www.tvmaze.com/" + type + "/" + id.Value.ToString(CultureInfo.InvariantCulture);
        }
    }
}
