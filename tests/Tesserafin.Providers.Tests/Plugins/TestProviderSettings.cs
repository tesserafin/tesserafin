using System;
using Tesserafin.Controller.Providers;
using Tesserafin.Model.MetadataProviders;

namespace Tesserafin.Providers.Tests.Plugins
{
    /// <summary>
    /// Provider settings in memory.
    /// </summary>
    public sealed class TestProviderSettings : IMetadataProviderSettings
    {
        /// <inheritdoc />
        public event EventHandler? Saved;

        /// <inheritdoc />
        public MetadataProviderSettings Current { get; private set; } = new();

        /// <inheritdoc />
        public void Save(MetadataProviderSettings settings)
        {
            Current = settings;
            Saved?.Invoke(this, EventArgs.Empty);
        }
    }
}
