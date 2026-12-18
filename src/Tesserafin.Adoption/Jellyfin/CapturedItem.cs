using System.Collections.Generic;

namespace Tesserafin.Adoption.Jellyfin;

/// <summary>
/// A captured Jellyfin item.
/// </summary>
/// <param name="Id">The Jellyfin item id.</param>
/// <param name="Type">The Jellyfin item type, such as <c>Movie</c>.</param>
/// <param name="Name">The item name.</param>
/// <param name="Path">The file path as Jellyfin sees it.</param>
/// <param name="ProviderIds">The provider identities.</param>
/// <param name="RunTimeTicks">The runtime.</param>
internal sealed record CapturedItem(
    string Id,
    string Type,
    string? Name,
    string? Path,
    IReadOnlyDictionary<string, string> ProviderIds,
    long? RunTimeTicks);
