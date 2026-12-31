using System.Collections.Generic;

namespace Tesserafin.Playback.Decision;

/// <summary>
/// A video codec a client can decode, and the limits within which it can decode it.
/// </summary>
/// <remarks>
/// The limits belong to this codec, not to the device as a whole: a client may decode H.264 up to 1080p
/// and HEVC up to 2160p.
/// </remarks>
/// <param name="Codec">The normalized codec name (for example <c>"h264"</c>).</param>
/// <param name="Profiles">The codec profiles the client supports. Empty means no profile restriction is expressed.</param>
/// <param name="MaxLevel">The highest codec level the client supports, or <see langword="null"/> if unbounded/unknown.</param>
/// <param name="MaxBitDepth">The highest bit depth the client supports, or <see langword="null"/> if unbounded/unknown.</param>
/// <param name="VideoRangeTypes">The video range types (for example <c>"SDR"</c>, <c>"HDR10"</c>) the client supports for this codec.</param>
/// <param name="MaxResolution">The maximum resolution the client supports for this codec, or <see langword="null"/> if unbounded/unknown.</param>
/// <param name="MaxBitrate">The maximum video bitrate the client supports for this codec, or <see langword="null"/> if unbounded/unknown.</param>
/// <param name="SupportsInterlaced">
/// Whether the client draws an interlaced picture without its comb lines, as a television does. Without
/// it, the server converts such a video: a browser decodes it, but shows both fields at once.
/// </param>
public sealed record VideoCodecCapability(
    string Codec,
    IReadOnlyList<string> Profiles,
    double? MaxLevel,
    int? MaxBitDepth,
    IReadOnlyList<string> VideoRangeTypes,
    Resolution? MaxResolution,
    int? MaxBitrate,
    bool SupportsInterlaced = false);
