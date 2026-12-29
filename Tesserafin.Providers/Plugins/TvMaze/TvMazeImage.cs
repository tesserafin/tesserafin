using System;

namespace Tesserafin.Providers.Plugins.TvMaze;

/// <summary>
/// The poster of a series.
/// </summary>
/// <param name="Medium">The poster at a small fixed size.</param>
/// <param name="Original">The poster as it was given to the catalogue.</param>
internal sealed record TvMazeImage(string? Medium, string? Original)
{
    private const string Host = "static.tvmaze.com";

    internal static bool IsOfTheCatalogue(string? url)
        => Uri.TryCreate(url, UriKind.Absolute, out var address)
           && address.Scheme == Uri.UriSchemeHttps
           && address.Host == Host;
}
