using Xunit;

namespace Tesserafin.Providers.Tests.Plugins
{
    /// <summary>
    /// Serialises every test class that sets <c>AudioDbArtistProvider.Current</c> or
    /// <c>AudioDbAlbumProvider.Current</c>, which are process-wide.
    /// </summary>
    [CollectionDefinition(Name, DisableParallelization = true)]
    public sealed class ProviderStaticState
    {
        /// <summary>The xUnit collection name.</summary>
        public const string Name = "provider-static-state";
    }
}
