using Microsoft.Extensions.Logging;
using Tesserafin.Controller.Entities.Movies;
using Tesserafin.Controller.Providers;
using Tesserafin.Model.IO;

namespace Tesserafin.XbmcMetadata.Providers
{
    /// <summary>
    /// Nfo provider for movies.
    /// </summary>
    public class MovieNfoProvider : BaseVideoNfoProvider<Movie>
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="MovieNfoProvider"/> class.
        /// </summary>
        /// <param name="logger">Instance of the <see cref="ILogger{MovieNfoProvider}"/> interface.</param>
        /// <param name="fileSystem">Instance of the <see cref="IFileSystem"/> interface.</param>
        /// <param name="providerManager">Instance of the <see cref="IProviderManager"/> interface.</param>
        /// <param name="directoryService">Instance of the <see cref="IDirectoryService"/> interface.</param>
        public MovieNfoProvider(
            ILogger<MovieNfoProvider> logger,
            IFileSystem fileSystem,
            IProviderManager providerManager,
            IDirectoryService directoryService)
            : base(logger, fileSystem, providerManager, directoryService)
        {
        }
    }
}
