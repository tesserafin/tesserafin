using System;
using System.Collections.Generic;

namespace Tesserafin.Adoption.Planning;

/// <summary>
/// A Tesserafin movie, episode or audio track, as the planner sees it.
/// </summary>
/// <param name="Id">The item id.</param>
/// <param name="Type">The item kind name: <c>Movie</c>, <c>Episode</c> or <c>Audio</c>.</param>
/// <param name="Path">The file path.</param>
/// <param name="ProviderIds">The provider identities.</param>
/// <param name="RunTimeTicks">The runtime.</param>
internal sealed record TargetItem(
    Guid Id,
    string Type,
    string? Path,
    IReadOnlyDictionary<string, string> ProviderIds,
    long? RunTimeTicks);
