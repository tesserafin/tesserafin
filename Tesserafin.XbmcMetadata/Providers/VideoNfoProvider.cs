using Microsoft.Extensions.Logging;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Providers;
using Tesserafin.Model.IO;

namespace Tesserafin.XbmcMetadata.Providers
{
    /// <summary>
    /// Nfo provider for videos.
    /// </summary>
    public class VideoNfoProvider : BaseVideoNfoProvider<Video>
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="VideoNfoProvider"/> class.
        /// </summary>
        /// <param name="logger">Instance of the <see cref="ILogger{VideoNfoProvider}"/> interface.</param>
        /// <param name="fileSystem">Instance of the <see cref="IFileSystem"/> interface.</param>
        /// <param name="providerManager">Instance of the <see cref="IProviderManager"/> interface.</param>
        /// <param name="directoryService">Instance of the <see cref="IDirectoryService"/> interface.</param>
        public VideoNfoProvider(
            ILogger<VideoNfoProvider> logger,
            IFileSystem fileSystem,
            IProviderManager providerManager,
            IDirectoryService directoryService)
            : base(logger, fileSystem, providerManager, directoryService)
        {
        }
    }
}
