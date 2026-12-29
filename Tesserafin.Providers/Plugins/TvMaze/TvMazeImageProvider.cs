using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Entities.TV;
using Tesserafin.Controller.Providers;
using Tesserafin.Model.Entities;
using Tesserafin.Model.Providers;

namespace Tesserafin.Providers.Plugins.TvMaze;

/// <summary>
/// Supplies the poster of a series that TVmaze has identified. A series without a TVmaze ID is never sent there:
/// its library may not use TVmaze.
/// </summary>
/// <param name="client">The shared TVmaze client.</param>
public sealed class TvMazeImageProvider(TvMazeClient client) : IRemoteImageProvider, IHasOrder
{
    /// <inheritdoc />
    public string Name => TvMazeClient.ProviderName;

    /// <inheritdoc />
    public int Order => 10;

    /// <inheritdoc />
    public bool Supports(BaseItem item) => item is Series;

    /// <inheritdoc />
    public IEnumerable<ImageType> GetSupportedImages(BaseItem item) => [ImageType.Primary];

    /// <inheritdoc />
    public async Task<IEnumerable<RemoteImageInfo>> GetImages(BaseItem item, CancellationToken cancellationToken)
    {
        if (TvMazeShowIds.ParseNumber(item.GetProviderId(MetadataProvider.TvMaze)) is not { } id)
        {
            return [];
        }

        var image = (await client.GetShowAsync(id, cancellationToken).ConfigureAwait(false))?.Image;
        if (!TvMazeImage.IsOfTheCatalogue(image?.Original))
        {
            return [];
        }

        return
        [
            new RemoteImageInfo
            {
                ProviderName = Name,
                Type = ImageType.Primary,
                Url = image!.Original,
                ThumbnailUrl = TvMazeImage.IsOfTheCatalogue(image.Medium) ? image.Medium : null
            }
        ];
    }

    /// <inheritdoc />
    public Task<HttpResponseMessage> GetImageResponse(string url, CancellationToken cancellationToken)
        => client.GetImageAsync(url, cancellationToken);
}
