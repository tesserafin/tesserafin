namespace Tesserafin.Model.MetadataProviders;

/// <summary>
/// What a provider says of an API key.
/// </summary>
public enum ProviderKeyState
{
    /// <summary>
    /// There is no key.
    /// </summary>
    Missing,

    /// <summary>
    /// The provider accepts the key.
    /// </summary>
    Accepted,

    /// <summary>
    /// The provider refuses the key.
    /// </summary>
    Refused,

    /// <summary>
    /// The provider gave no usable answer: nothing is known of the key.
    /// </summary>
    Unreachable
}
