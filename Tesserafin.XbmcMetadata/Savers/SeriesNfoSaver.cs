using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Xml;
using Microsoft.Extensions.Logging;
using Tesserafin.Controller.Configuration;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Entities.TV;
using Tesserafin.Controller.Library;
using Tesserafin.Model.Entities;
using Tesserafin.Model.IO;

namespace Tesserafin.XbmcMetadata.Savers
{
    /// <summary>
    /// Nfo saver for series.
    /// </summary>
    public class SeriesNfoSaver : BaseNfoSaver
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="SeriesNfoSaver"/> class.
        /// </summary>
        /// <param name="fileSystem">The file system.</param>
        /// <param name="configurationManager">the server configuration manager.</param>
        /// <param name="libraryManager">The library manager.</param>
        /// <param name="itemPeopleService">The item people service.</param>
        /// <param name="logger">The logger.</param>
        /// <param name="mediaSourceManager">The media source manager.</param>
        public SeriesNfoSaver(
            IFileSystem fileSystem,
            IServerConfigurationManager configurationManager,
            ILibraryManager libraryManager,
            IItemPeopleService itemPeopleService,
            ILogger<SeriesNfoSaver> logger,
            IMediaSourceManager mediaSourceManager)
            : base(fileSystem, configurationManager, libraryManager, itemPeopleService, logger, mediaSourceManager)
        {
        }

        /// <inheritdoc />
        protected override string GetLocalSavePath(BaseItem item)
            => Path.Combine(item.Path, "tvshow.nfo");

        /// <inheritdoc />
        protected override string GetRootElementName(BaseItem item)
            => "tvshow";

        /// <inheritdoc />
        public override bool IsEnabledFor(BaseItem item, ItemUpdateType updateType)
            => item.SupportsLocalMetadata && item is Series && updateType >= MinimumUpdateType;

        /// <inheritdoc />
        protected override void WriteCustomElements(BaseItem item, XmlWriter writer)
        {
            var series = (Series)item;

            if (item.TryGetProviderId(MetadataProvider.Tvdb, out var tvdb))
            {
                writer.WriteElementString("id", tvdb);

                writer.WriteStartElement("episodeguide");

                var language = item.GetPreferredMetadataLanguage();
                language = string.IsNullOrEmpty(language)
                    ? "en"
                    : language;

                writer.WriteStartElement("url");
                writer.WriteAttributeString("cache", tvdb + ".xml");
                writer.WriteString(
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "http://www.thetvdb.com/api/1D62F2F90030C444/series/{0}/all/{1}.zip",
                        tvdb,
                        language));
                writer.WriteEndElement();

                writer.WriteEndElement();
            }

            writer.WriteElementString("season", "-1");
            writer.WriteElementString("episode", "-1");

            if (series.Status.HasValue)
            {
                writer.WriteElementString("status", series.Status.Value.ToString());
            }
        }

        /// <inheritdoc />
        protected override IEnumerable<string> GetTagsUsed(BaseItem item)
        {
            foreach (var tag in base.GetTagsUsed(item))
            {
                yield return tag;
            }

            yield return "id";
            yield return "episodeguide";
            yield return "season";
            yield return "episode";
            yield return "status";
            yield return "displayorder";
        }
    }
}
