#nullable disable

using System;
using System.Collections.Generic;
using Tesserafin.Common.Configuration;
using Tesserafin.Common.Plugins;
using Tesserafin.Controller.Plugins;
using Tesserafin.Model.Plugins;
using Tesserafin.Model.Serialization;
using Tesserafin.Providers.Plugins.StudioImages.Configuration;

namespace Tesserafin.Providers.Plugins.StudioImages
{
    /// <summary>
    /// Artwork Plugin class.
    /// </summary>
    public class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages, IHasEmbeddedImage
    {
        /// <summary>
        /// Artwork repository URL.
        /// </summary>
        public const string DefaultServer = "https://raw.githubusercontent.com/jellyfin/emby-artwork/master/studios";

        /// <summary>
        /// Initializes a new instance of the <see cref="Plugin"/> class.
        /// </summary>
        /// <param name="applicationPaths">application paths.</param>
        /// <param name="xmlSerializer">xml serializer.</param>
        public Plugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer)
            : base(applicationPaths, xmlSerializer)
        {
            Instance = this;
        }

        /// <summary>
        /// Gets the instance of Artwork plugin.
        /// </summary>
        public static Plugin Instance { get; private set; }

        /// <inheritdoc/>
        public override Guid Id => new Guid("872a7849-1171-458d-a6fb-3de3d442ad30");

        /// <inheritdoc/>
        public override string Name => "Studio Images";

        /// <inheritdoc/>
        public override string Description => "Get artwork for studios from any Tesserafin-compatible repository.";

        // TODO remove when plugin removed from server.

        /// <inheritdoc/>
        public override string ConfigurationFileName => "Tesserafin.Plugin.StudioImages.xml";

        /// <inheritdoc/>
        public string ImageResourceName => GetType().Namespace + ".tesserafin-plugin-studioimages.svg";

        /// <inheritdoc/>
        public IEnumerable<PluginPageInfo> GetPages()
        {
            yield return new PluginPageInfo
            {
                Name = Name,
                EmbeddedResourcePath = GetType().Namespace + ".Configuration.config.html"
            };
        }
    }
}
