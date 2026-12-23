using System.Collections.Generic;

namespace Tesserafin.Playback.Decision;

/// <summary>
/// What a client can decode as-is (<see cref="Decode"/>), and what the server should produce for it when
/// it must transcode (<see cref="OutputProfiles"/>).
/// </summary>
/// <remarks>
/// The two are kept apart so that the client's own order of preference between transcoding targets
/// reaches the engine.
/// </remarks>
/// <param name="Decode">What the client can read without any server-side transformation.</param>
/// <param name="OutputProfiles">
/// What the server should produce when it must transcode, in the client's preference order (index 0 =
/// most preferred). When empty, the engine uses its own default target.
/// </param>
public sealed record ClientCapabilities(
    DecodeCapabilities Decode,
    IReadOnlyList<PlaybackOutputProfile> OutputProfiles);
