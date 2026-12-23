using System.Collections.Generic;

namespace Tesserafin.Playback.Decision;

/// <summary>
/// One direct-play combination a client declares: this exact container packaged with this exact
/// video codec and this exact audio codec (for <see cref="MediaKind.Video"/>), or this exact
/// container with this exact audio codec (for <see cref="MediaKind.Audio"/>).
/// </summary>
/// <remarks>
/// A client that declares MP4 with H.264, and WebM with VP9, has not declared MP4 with VP9. Merging the
/// profiles into one set of containers and one set of codecs would lose that, and the stream would fail
/// on the client instead of being refused here.
/// </remarks>
/// <param name="Type">Whether this profile is for audio-only or video (with or without audio) direct play.</param>
/// <param name="Containers">The containers this profile accepts. Empty means any container.</param>
/// <param name="VideoCodecs">
/// The video codecs this profile accepts. Empty means any video codec. Always empty for a
/// <see cref="MediaKind.Audio"/> profile.
/// </param>
/// <param name="AudioCodecs">The audio codecs this profile accepts. Empty means any audio codec.</param>
public sealed record DecodeProfile(
    MediaKind Type,
    IReadOnlyList<string> Containers,
    IReadOnlyList<string> VideoCodecs,
    IReadOnlyList<string> AudioCodecs);
