using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;

namespace Tesserafin.MediaEncoding.Encoder;

/// <summary>
/// Puts together a picture that is stored in tiles, each being a video stream of its own, as in the HEIC
/// photos of a telephone.
/// </summary>
internal static class TiledPicture
{
    private static readonly JsonSerializerOptions _json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    /// <summary>
    /// Gets the FFmpeg filter that puts the tiles of the main picture in their places.
    /// </summary>
    /// <param name="probe">What ffprobe says of the stream groups of the file, in JSON.</param>
    /// <returns>The filter, or <c>null</c> if the picture is in one piece.</returns>
    public static string? GetFilter(string probe)
    {
        if (string.IsNullOrWhiteSpace(probe))
        {
            return null;
        }

        var grids = JsonSerializer.Deserialize<Probe>(probe, _json)?.StreamGroups?.Where(group => group.Type == "Tile Grid").ToList() ?? [];
        var grid = grids.FirstOrDefault(group => group.Disposition?.Default == 1) ?? grids.FirstOrDefault();
        if (grid?.Components is not [{ Subcomponents: { Count: > 0 } tiles } picture, ..] || grid.Streams is not { } streams)
        {
            return null;
        }

        var inputs = string.Concat(tiles.Select(tile => Invariant($"[0:{streams[tile.StreamIndex].Index}]")));
        var placed = tiles.Count == 1
            ? string.Empty
            : Invariant($"xstack=inputs={tiles.Count}:layout=") + string.Join('|', tiles.Select(tile => Invariant($"{tile.TileHorizontalOffset}_{tile.TileVerticalOffset}"))) + ",";
        return inputs + placed + Invariant($"crop={picture.Width}:{picture.Height}:{picture.HorizontalOffset}:{picture.VerticalOffset}");
    }

    private static string Invariant(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);

    private sealed record Probe(IReadOnlyList<Group>? StreamGroups);

    private sealed record Group(string? Type, IReadOnlyList<Picture>? Components, IReadOnlyList<Stream>? Streams, Disposition? Disposition);

    private sealed record Disposition(int Default);

    private sealed record Picture(int Width, int Height, int HorizontalOffset, int VerticalOffset, IReadOnlyList<Tile>? Subcomponents);

    private sealed record Tile(int StreamIndex, int TileHorizontalOffset, int TileVerticalOffset);

    private sealed record Stream(int Index);
}
