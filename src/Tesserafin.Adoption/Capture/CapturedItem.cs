using System.Collections.Generic;

namespace Tesserafin.Adoption.Capture;

/// <summary>
/// A captured source item.
/// </summary>
/// <param name="Id">The source item id.</param>
/// <param name="Type">The source item type, such as <c>Movie</c>.</param>
/// <param name="Name">The item name.</param>
/// <param name="Path">The file path as the source server sees it.</param>
/// <param name="ProviderIds">The provider identities.</param>
/// <param name="RunTimeTicks">The runtime.</param>
/// <param name="OtherVersions">The other files of the same film or episode.</param>
internal sealed record CapturedItem(
    string Id,
    string Type,
    string? Name,
    string? Path,
    IReadOnlyDictionary<string, string> ProviderIds,
    long? RunTimeTicks,
    IReadOnlyList<CapturedVersion>? OtherVersions = null);
