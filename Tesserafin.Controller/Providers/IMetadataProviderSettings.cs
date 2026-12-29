using System;
using Tesserafin.Model.MetadataProviders;

namespace Tesserafin.Controller.Providers;

/// <summary>
/// Holds the settings of the metadata providers that come with the server.
/// </summary>
public interface IMetadataProviderSettings
{
    /// <summary>
    /// Occurs when the settings were saved.
    /// </summary>
    event EventHandler? Saved;

    /// <summary>
    /// Gets the settings in use.
    /// </summary>
    MetadataProviderSettings Current { get; }

    /// <summary>
    /// Stores the settings and uses them from now on.
    /// </summary>
    /// <param name="settings">The settings.</param>
    void Save(MetadataProviderSettings settings);
}
