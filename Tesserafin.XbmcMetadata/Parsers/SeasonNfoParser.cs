using System.Xml;
using Microsoft.Extensions.Logging;
using Tesserafin.Controller.Entities.TV;
using Tesserafin.Controller.Extensions;
using Tesserafin.Controller.Providers;

namespace Tesserafin.XbmcMetadata.Parsers
{
    /// <summary>
    /// Nfo parser for seasons.
    /// </summary>
    public class SeasonNfoParser : BaseNfoParser<Season>
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="SeasonNfoParser"/> class.
        /// </summary>
        /// <param name="logger">Instance of the <see cref="ILogger"/> interface.</param>
        /// <param name="providerManager">Instance of the <see cref="IProviderManager"/> interface.</param>
        /// <param name="directoryService">Instance of the <see cref="DirectoryService"/> interface.</param>
        public SeasonNfoParser(
            ILogger logger,
            IProviderManager providerManager,
            IDirectoryService directoryService)
            : base(logger, providerManager, directoryService)
        {
        }

        /// <inheritdoc />
        protected override void FetchDataFromXmlNode(XmlReader reader, MetadataResult<Season> itemResult)
        {
            var item = itemResult.Item;

            switch (reader.Name)
            {
                case "seasonnumber":
                    if (reader.TryReadInt(out var seasonNumber))
                    {
                        item.IndexNumber = seasonNumber;
                    }

                    break;
                case "seasonname":
                    item.Name = reader.ReadNormalizedString();
                    break;
                default:
                    base.FetchDataFromXmlNode(reader, itemResult);
                    break;
            }
        }
    }
}
