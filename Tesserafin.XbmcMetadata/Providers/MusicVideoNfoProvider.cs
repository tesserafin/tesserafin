using Microsoft.Extensions.Logging;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Providers;
using Tesserafin.Model.IO;

namespace Tesserafin.XbmcMetadata.Providers
{
    /// <summary>
    /// Nfo provider for music videos.
    /// </summary>
    public class MusicVideoNfoProvider : BaseVideoNfoProvider<MusicVideo>
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="MusicVideoNfoProvider"/> class.
        /// </summary>
        /// <param name="logger">Instance of the <see cref="ILogger{SeasonNfoProvider}"/> interface.</param>
        /// <param name="fileSystem">Instance of the <see cref="IFileSystem"/> interface.</param>
        /// <param name="providerManager">Instance of the <see cref="IProviderManager"/> interface.</param>
        /// <param name="directoryService">Instance of the <see cref="IDirectoryService"/> interface.</param>
        public MusicVideoNfoProvider(
            ILogger<MusicVideoNfoProvider> logger,
            IFileSystem fileSystem,
            IProviderManager providerManager,
            IDirectoryService directoryService)
            : base(logger, fileSystem, providerManager, directoryService)
        {
        }
    }
}
