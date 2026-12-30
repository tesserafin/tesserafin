using System;
using System.Collections.Generic;
using System.Linq;
using Tesserafin.Playback.Decision;

namespace Tesserafin.MediaEncoding.Playback;

/// <summary>
/// What a client declares, narrowed to what a session executes (<see cref="ExecutablePlan"/>), so that the
/// engine decides on an output this server produces when the client accepts one. No codec is added that the
/// client does not decode.
/// </summary>
internal static class SessionCapabilities
{
    /// <summary>
    /// Puts the codec a session encodes to first in each output profile. The engine encodes to the first
    /// codec of a profile, and a browser declares its fMP4 profile as <c>av1, hevc, h264</c> whatever this
    /// server encodes fast enough. The others stay behind: a profile also says which streams it carries as
    /// they are.
    /// </summary>
    /// <param name="declared">The capabilities the client declared.</param>
    /// <param name="encodesOnCard">Whether the graphics card encodes to a codec.</param>
    /// <returns>The capabilities the engine decides with.</returns>
    public static ClientCapabilities WithExecutableTargetsFirst(this ClientCapabilities declared, Func<string, bool> encodesOnCard)
        => declared with
        {
            OutputProfiles =
            [
                .. declared.OutputProfiles.Select(profile => profile with
                {
                    VideoCodecs = VideoTargetFirst(profile, declared.Decode, encodesOnCard),
                    AudioCodecs = First("aac", profile.AudioCodecs, declared.Decode.AudioCodecs.Any(codec => Is(codec.Codec, "aac"))),
                })
            ],
        };

    /// <summary>
    /// Puts a codec for an amplifier first, where the client takes more channels of it than a plan keeps.
    /// </summary>
    /// <param name="declared">The capabilities the engine decided with.</param>
    /// <param name="plan">The plan that loses channels.</param>
    /// <returns>The capabilities to decide with again, or <see langword="null"/> when no codec keeps more channels.</returns>
    public static ClientCapabilities? WithMoreChannels(this ClientCapabilities declared, PlaybackExecutionPlan plan)
    {
        if (!plan.Transforms.Contains(TransformKind.Downmix))
        {
            return null;
        }

        var better = ExecutablePlan.CodecsForAnAmplifier.FirstOrDefault(codec
            => declared.OutputProfiles.Any(profile => Offers(profile, codec))
                && declared.Decode.AudioCodecs.Any(accepted => Is(accepted.Codec, codec) && !(accepted.MaxChannels <= plan.AudioChannels)));
        return better is null
            ? null
            : declared with
            {
                OutputProfiles = [.. declared.OutputProfiles.Select(profile => Offers(profile, better) ? profile with { AudioCodecs = First(better, profile.AudioCodecs, false) } : profile)],
            };

        // An ADTS stream holds AAC only.
        static bool Offers(PlaybackOutputProfile profile, string codec)
            => !Is(profile.Container, "aac") && profile.AudioCodecs.Contains(codec, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Leaves out the subtitles delivered inside the output: an external track or a burnt-in subtitle
    /// remains, where the client declares one.
    /// </summary>
    /// <param name="declared">The capabilities the engine decided with.</param>
    /// <returns>The capabilities to decide with again.</returns>
    public static ClientCapabilities WithoutSubtitleInOutput(this ClientCapabilities declared)
        => declared with
        {
            Decode = declared.Decode with
            {
                SubtitleDelivery = [.. declared.Decode.SubtitleDelivery.Where(subtitle => subtitle.Method is SubtitleDeliveryMethod.External or SubtitleDeliveryMethod.Burn)],
            },
        };

    /// <summary>
    /// Declares a codec as SDR only, so that the engine tone-maps to SDR instead of another HDR range.
    /// </summary>
    /// <param name="declared">The capabilities the engine decided with.</param>
    /// <param name="videoCodec">The codec the plan encodes to.</param>
    /// <returns>The capabilities to decide with again, or <see langword="null"/> when the client does not accept that codec in SDR.</returns>
    public static ClientCapabilities? WithSdrOnly(this ClientCapabilities declared, string? videoCodec)
    {
        var target = declared.Decode.VideoCodecs.FirstOrDefault(codec => Is(codec.Codec, videoCodec));
        if (target is null || !target.VideoRangeTypes.Contains("SDR", StringComparer.OrdinalIgnoreCase))
        {
            return null;
        }

        return declared with
        {
            Decode = declared.Decode with
            {
                VideoCodecs = [.. declared.Decode.VideoCodecs.Select(codec => ReferenceEquals(codec, target) ? codec with { VideoRangeTypes = ["SDR"] } : codec)],
            },
        };
    }

    /// <summary>
    /// AV1 and HEVC give a better picture than H.264 for the same connection, but only a graphics card
    /// encodes them as fast as the film plays. They go out in fMP4 segments, and in SDR.
    /// </summary>
    private static string[] VideoTargetFirst(PlaybackOutputProfile profile, DecodeCapabilities decode, Func<string, bool> encodesOnCard)
    {
        var codecs = First("h264", profile.VideoCodecs, decode.VideoCodecs.Any(codec => Is(codec.Codec, "h264")));
        if (profile.Protocol != StreamingProtocol.Hls || !Is(profile.Container, "mp4"))
        {
            return codecs;
        }

        var better = ExecutablePlan.CodecsForTheCard.FirstOrDefault(codec
            => codecs.Contains(codec, StringComparer.OrdinalIgnoreCase)
                && decode.VideoCodecs.Any(accepted => Is(accepted.Codec, codec)
                    && (accepted.VideoRangeTypes.Count == 0 || accepted.VideoRangeTypes.Contains("SDR", StringComparer.OrdinalIgnoreCase)))
                && encodesOnCard(codec));
        return better is null ? codecs : First(better, codecs, true);
    }

    /// <summary>
    /// A profile that lists codecs of this kind, but not the executable one, gains it when the client
    /// decodes it. A profile that lists none (the video codecs of an audio output) stays as it is.
    /// </summary>
    private static string[] First(string executable, IReadOnlyList<string> codecs, bool clientDecodesIt)
    {
        var others = codecs.Where(codec => !Is(codec, executable)).ToArray();
        return codecs.Count != others.Length || (codecs.Count > 0 && clientDecodesIt) ? [executable, .. others] : others;
    }

    private static bool Is(string? codec, string? expected)
        => string.Equals(codec, expected, StringComparison.OrdinalIgnoreCase);
}
