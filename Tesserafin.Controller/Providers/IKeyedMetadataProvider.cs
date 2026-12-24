namespace Tesserafin.Controller.Providers;

/// <summary>
/// A metadata provider that needs an API key. Without one it returns nothing.
/// </summary>
public interface IKeyedMetadataProvider : IMetadataProvider
{
    /// <summary>
    /// Gets a value indicating whether an API key is configured.
    /// </summary>
    bool IsConfigured { get; }
}
