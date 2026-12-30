using System.Globalization;
using System.Xml;
using Microsoft.Extensions.Logging;
using Tesserafin.Controller.Entities.TV;
using Tesserafin.Controller.Providers;

namespace Tesserafin.XbmcMetadata.Parsers
{
    /// <summary>
    /// NFO parser for seasons based on series NFO.
    /// </summary>
    public class SeriesNfoSeasonParser : BaseNfoParser<Season>
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="SeriesNfoSeasonParser"/> class.
        /// </summary>
        /// <param name="logger">Instance of the <see cref="ILogger"/> interface.</param>
        /// <param name="providerManager">Instance of the <see cref="IProviderManager"/> interface.</param>
        /// <param name="directoryService">Instance of the <see cref="IDirectoryService"/> interface.</param>
        public SeriesNfoSeasonParser(
            ILogger logger,
            IProviderManager providerManager,
            IDirectoryService directoryService)
            : base(logger, providerManager, directoryService)
        {
        }

        /// <inheritdoc />
        protected override bool SupportsUrlAfterClosingXmlTag => true;

        /// <inheritdoc />
        protected override void FetchDataFromXmlNode(XmlReader reader, MetadataResult<Season> itemResult)
        {
            var item = itemResult.Item;

            if (reader.Name == "namedseason")
            {
                var parsed = int.TryParse(reader.GetAttribute("number"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var seasonNumber);
                var name = reader.ReadElementContentAsString();

                if (parsed && !string.IsNullOrWhiteSpace(name) && item.IndexNumber.HasValue && seasonNumber == item.IndexNumber.Value)
                {
                    item.Name = name;
                }
            }
            else
            {
                reader.Skip();
            }
        }
    }
}
