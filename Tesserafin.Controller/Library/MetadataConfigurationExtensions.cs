#pragma warning disable CS1591

using Tesserafin.Common.Configuration;
using Tesserafin.Model.Configuration;

namespace Tesserafin.Controller.Library
{
    public static class MetadataConfigurationExtensions
    {
        public static MetadataConfiguration GetMetadataConfiguration(this IConfigurationManager config)
            => config.GetConfiguration<MetadataConfiguration>("metadata");
    }
}
