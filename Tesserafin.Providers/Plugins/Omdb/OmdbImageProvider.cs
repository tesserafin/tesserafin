#nullable disable

#pragma warning disable CS1591

using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Tesserafin.Common.Net;
using Tesserafin.Controller.Configuration;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Entities.Movies;
using Tesserafin.Controller.Entities.TV;
using Tesserafin.Controller.Providers;
using Tesserafin.Model.Entities;
using Tesserafin.Model.IO;
using Tesserafin.Model.Providers;

namespace Tesserafin.Providers.Plugins.Omdb
{
    public class OmdbImageProvider : IRemoteImageProvider, IHasOrder
    {
        private readonly IHttpClientFactory _httpClientFactory;
        private readonly OmdbProvider _omdbProvider;

        public OmdbImageProvider(IHttpClientFactory httpClientFactory, IFileSystem fileSystem, IServerConfigurationManager configurationManager, OmdbApi omdbApi, ILogger<OmdbImageProvider> logger)
        {
            _httpClientFactory = httpClientFactory;
            _omdbProvider = new OmdbProvider(_httpClientFactory, fileSystem, configurationManager, omdbApi, logger);
        }

        public string Name => "The Open Movie Database";

        // After other internet providers, because they're better
        // But before fallback providers like screengrab
        public int Order => 90;

        public IEnumerable<ImageType> GetSupportedImages(BaseItem item)
        {
            yield return ImageType.Primary;
        }

        public async Task<IEnumerable<RemoteImageInfo>> GetImages(BaseItem item, CancellationToken cancellationToken)
        {
            var imdbId = item.GetProviderId(MetadataProvider.Imdb);
            if (string.IsNullOrWhiteSpace(imdbId))
            {
                return Enumerable.Empty<RemoteImageInfo>();
            }

            var rootObject = await _omdbProvider.GetRootObject(imdbId, cancellationToken).ConfigureAwait(false);

            // Null means no operator-supplied OMDb key, so no request was issued and there is
            // nothing to offer. Dereferencing here would turn "not configured" into a crash.
            if (rootObject is null)
            {
                return Enumerable.Empty<RemoteImageInfo>();
            }

            if (string.IsNullOrEmpty(rootObject.Poster))
            {
                return Enumerable.Empty<RemoteImageInfo>();
            }

            // the poster url is sometimes higher quality than the poster api
            return new[]
            {
                new RemoteImageInfo
                {
                    ProviderName = Name,
                    Url = rootObject.Poster
                }
            };
        }

        public Task<HttpResponseMessage> GetImageResponse(string url, CancellationToken cancellationToken)
        {
            return _httpClientFactory.CreateClient(NamedClient.Default).GetAsync(url, cancellationToken);
        }

        public bool Supports(BaseItem item)
        {
            return item is Movie || item is Trailer || item is Episode;
        }
    }
}
