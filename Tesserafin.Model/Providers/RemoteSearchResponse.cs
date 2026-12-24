using System.Collections.Generic;

namespace Tesserafin.Model.Providers;

/// <summary>The matches of a remote search, and what each provider answered.</summary>
/// <param name="Results">The matches of the providers that answered.</param>
/// <param name="Sources">Every provider for this type of item, in search order.</param>
public sealed record RemoteSearchResponse(
    IReadOnlyList<RemoteSearchResult> Results,
    IReadOnlyList<RemoteSearchSource> Sources);
