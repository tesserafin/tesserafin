using System.Collections.Generic;

namespace Tesserafin.Playback.Decision;

/// <summary>
/// What a client can read as-is: the combinations it can play directly, and the codecs and subtitle
/// formats it can decode, each with its limits. The whole set travels with the request, so a decision
/// can be reproduced from the request alone.
/// </summary>
/// <remarks>
/// It says nothing about what the server should produce when it must transcode: that is
/// <see cref="ClientCapabilities.OutputProfiles"/>.
/// </remarks>
/// <param name="DirectPlayProfiles">
/// The container and codec combinations the client can play without transcoding, in declared order.
/// <see cref="VideoCodecs"/> and <see cref="AudioCodecs"/> give the decode limits of each codec,
/// whatever the container.
/// </param>
/// <param name="VideoCodecs">The video codecs the client can decode, and their limits.</param>
/// <param name="AudioCodecs">The audio codecs the client can decode, and their limits.</param>
/// <param name="SubtitleDelivery">The subtitle formats the client can render, and how it wants them delivered.</param>
/// <param name="SupportsHls">Whether the client can play HLS renditions.</param>
/// <param name="SupportsDash">Whether the client can play DASH renditions.</param>
public sealed record DecodeCapabilities(
    IReadOnlyList<DecodeProfile> DirectPlayProfiles,
    IReadOnlyList<VideoCodecCapability> VideoCodecs,
    IReadOnlyList<AudioCodecCapability> AudioCodecs,
    IReadOnlyList<SubtitleCapability> SubtitleDelivery,
    bool SupportsHls,
    bool SupportsDash);
