using System;
using System.Linq;
using Tesserafin.Playback.Decision;

namespace Tesserafin.MediaEncoding.Playback;

/// <summary>
/// Which plans a session route executes. The executor works from the plan alone and never decides again:
/// it copies streams, and encodes video to H.264, HEVC or AV1 and audio to AAC, AC-3 or E-AC-3. The engine
/// knows more formats than that, so a plan outside of these definitions is refused when the session is
/// created.
/// </summary>
public static class ExecutablePlan
{
    /// <summary>
    /// The codecs only a graphics card encodes as fast as the film plays, the best one first.
    /// </summary>
    internal static readonly string[] CodecsForTheCard = ["av1", "hevc"];

    /// <summary>
    /// The codecs an amplifier takes as they are, the one that most of them know first. They carry six
    /// channels over a link that carries two of decoded sound, as the return channel of a television does.
    /// </summary>
    internal static readonly string[] CodecsForAnAmplifier = ["ac3", "eac3"];

    /// <summary>
    /// Determines whether the HLS route or the progressive route of a session produces a plan.
    /// </summary>
    /// <param name="plan">The execution plan.</param>
    /// <returns><see langword="true"/> if a session route produces this plan.</returns>
    public static bool IsSessionOutput(PlaybackExecutionPlan? plan)
        => IsHls(plan) || IsProgressive(plan);

    /// <summary>
    /// Determines whether the HLS route of a session produces a plan.
    /// </summary>
    /// <param name="plan">The execution plan.</param>
    /// <returns><see langword="true"/> if the HLS route produces this plan.</returns>
    public static bool IsHls(PlaybackExecutionPlan? plan)
        => IsRemux(plan) || IsAudioRemux(plan) || IsTranscode(plan) || IsAudioTranscode(plan);

    /// <summary>
    /// Determines whether the progressive route of a session produces a plan: what the HLS route would
    /// produce, as one HTTP stream, for a client that declares no HLS output. A video goes out in
    /// MPEG-TS or Matroska, an audio track in ADTS AAC or MPEG-TS.
    /// </summary>
    /// <param name="plan">The execution plan.</param>
    /// <returns><see langword="true"/> if the progressive route produces this plan.</returns>
    public static bool IsProgressive(PlaybackExecutionPlan? plan)
        => plan is { Protocol: StreamingProtocol.Http }
            && (plan.VideoStreamIndex is null
                ? plan.Container is "ts" || (plan.Container is "aac" && Is(plan.AudioCodec, "aac"))
                : plan.Container is "ts" or "mkv")
            && IsHls(plan with { Protocol = StreamingProtocol.Hls, Container = "ts" });

    /// <summary>
    /// Determines whether a plan copies a video and its audio into HLS segments. A subtitle is delivered
    /// beside the stream.
    /// </summary>
    /// <param name="plan">The execution plan.</param>
    /// <returns><see langword="true"/> if the plan is an executable remux.</returns>
    internal static bool IsRemux(PlaybackExecutionPlan? plan)
        => plan is { Method: PlaybackMethod.Remux, VideoStreamIndex: not null, SubtitleDelivery: null or SubtitleDeliveryMethod.External }
            && IsInHlsSegments(plan)
            && NamesItsCodecs(plan)
            && plan.Transforms.Contains(TransformKind.RemuxContainer)
            && plan.Transforms.All(transform => transform is TransformKind.RemuxContainer
                or TransformKind.CopyVideo or TransformKind.CopyAudio
                or TransformKind.ExtractSubtitle or TransformKind.ConvertSubtitle);

    /// <summary>
    /// Determines whether a plan copies one audio stream, and nothing else, into HLS segments.
    /// </summary>
    /// <param name="plan">The execution plan.</param>
    /// <returns><see langword="true"/> if the plan is an executable audio remux.</returns>
    internal static bool IsAudioRemux(PlaybackExecutionPlan? plan)
        => plan is { Method: PlaybackMethod.Remux, VideoStreamIndex: null, AudioStreamIndex: not null, SubtitleStreamIndex: null }
            && IsInHlsSegments(plan)
            && NamesItsCodecs(plan)
            && plan.Transforms.Contains(TransformKind.CopyAudio)
            && plan.Transforms.All(transform => transform is TransformKind.RemuxContainer or TransformKind.CopyAudio);

    /// <summary>
    /// Determines whether a plan encodes the video, the audio or both into HLS segments, and copies the
    /// other one. The video stays in the range of its source or is tone-mapped to SDR; a subtitle is
    /// delivered beside the stream or burnt into the encoded video.
    /// </summary>
    /// <param name="plan">The execution plan.</param>
    /// <returns><see langword="true"/> if the plan is an executable transcode.</returns>
    internal static bool IsTranscode(PlaybackExecutionPlan? plan)
        => plan is { Method: PlaybackMethod.Transcode, VideoStreamIndex: not null }
            && IsInHlsSegments(plan)
            && NamesItsCodecs(plan)
            && !EncodesToAnotherCodec(plan)
            && (plan.Transforms.Contains(TransformKind.TranscodeVideo) || plan.Transforms.Contains(TransformKind.TranscodeAudio))
            && plan.Transforms.Contains(TransformKind.TranscodeVideo) != plan.Transforms.Contains(TransformKind.CopyVideo)
            && (plan.AudioStreamIndex is null || plan.Transforms.Contains(TransformKind.TranscodeAudio) != plan.Transforms.Contains(TransformKind.CopyAudio))
            && plan.Transforms.All(transform => transform is TransformKind.RemuxContainer
                or TransformKind.TranscodeVideo or TransformKind.CopyVideo
                or TransformKind.TranscodeAudio or TransformKind.CopyAudio or TransformKind.Downmix
                or TransformKind.ExtractSubtitle or TransformKind.ConvertSubtitle or TransformKind.BurnInSubtitle
                or TransformKind.Tonemap)
            && (plan.Transforms.Contains(TransformKind.Tonemap) ? IsToneMappingToSdr(plan) : plan.VideoRange is null)
            && plan.SubtitleDelivery switch
            {
                null or SubtitleDeliveryMethod.External => !plan.Transforms.Contains(TransformKind.BurnInSubtitle),
                SubtitleDeliveryMethod.Burn => plan.SubtitleStreamIndex is not null
                    && plan.Transforms.Contains(TransformKind.BurnInSubtitle)
                    && plan.Transforms.Contains(TransformKind.TranscodeVideo),
                _ => false,
            };

    /// <summary>
    /// Determines whether a plan encodes one audio stream, and nothing else, into HLS segments. It may
    /// be down-mixed.
    /// </summary>
    /// <param name="plan">The execution plan.</param>
    /// <returns><see langword="true"/> if the plan is an executable audio transcode.</returns>
    internal static bool IsAudioTranscode(PlaybackExecutionPlan? plan)
        => plan is { Method: PlaybackMethod.Transcode, VideoStreamIndex: null, AudioStreamIndex: not null, SubtitleStreamIndex: null }
            && IsInHlsSegments(plan)
            && !EncodesToAnotherCodec(plan)
            && plan.Transforms.Contains(TransformKind.TranscodeAudio)
            && plan.Transforms.All(transform => transform is TransformKind.RemuxContainer or TransformKind.TranscodeAudio or TransformKind.Downmix);

    /// <summary>
    /// Determines whether a plan tone-maps an HDR video it encodes to SDR. The executor maps to no other
    /// range.
    /// </summary>
    /// <param name="plan">The execution plan.</param>
    /// <returns><see langword="true"/> if the plan tone-maps to SDR.</returns>
    internal static bool IsToneMappingToSdr(PlaybackExecutionPlan plan)
        => plan.Transforms.Contains(TransformKind.Tonemap)
            && plan.Transforms.Contains(TransformKind.TranscodeVideo)
            && Is(plan.VideoRange, "SDR");

    /// <summary>
    /// Determines whether a plan encodes to an HDR range, as an HDR10 output made from Dolby Vision.
    /// </summary>
    /// <param name="plan">The execution plan.</param>
    /// <returns><see langword="true"/> if the plan keeps an HDR range in its encode.</returns>
    internal static bool EncodesToHdr(PlaybackExecutionPlan plan)
        => plan is { Method: PlaybackMethod.Transcode, VideoRange: not null }
            && plan.Transforms.Contains(TransformKind.Tonemap)
            && !Is(plan.VideoRange, "SDR");

    /// <summary>
    /// Determines whether a plan converts its source and delivers the subtitle inside the output: embedded,
    /// or as an HLS rendition.
    /// </summary>
    /// <param name="plan">The execution plan.</param>
    /// <returns><see langword="true"/> if the plan writes a subtitle into its output.</returns>
    internal static bool WritesSubtitleIntoOutput(PlaybackExecutionPlan plan)
        => plan is
        {
            Method: not PlaybackMethod.DirectPlay,
            SubtitleDelivery: SubtitleDeliveryMethod.Embed or SubtitleDeliveryMethod.Hls,
        };

    /// <summary>
    /// Determines whether a plan encodes a stream to a codec the executor does not write: it writes AAC,
    /// AC-3, E-AC-3, H.264, and HEVC or AV1 in fMP4 segments.
    /// </summary>
    /// <param name="plan">The execution plan.</param>
    /// <returns><see langword="true"/> if the plan encodes to a codec the executor does not write.</returns>
    internal static bool EncodesToAnotherCodec(PlaybackExecutionPlan plan)
        => (plan.Transforms.Contains(TransformKind.TranscodeVideo) && !Is(plan.VideoCodec, "h264") && !(IsForTheCard(plan) && Is(plan.Container, "mp4")))
            || (plan.Transforms.Contains(TransformKind.TranscodeAudio) && !Is(plan.AudioCodec, "aac") && !IsForAnAmplifier(plan.AudioCodec));

    /// <summary>
    /// Determines whether a plan encodes its video to a codec that only a graphics card encodes fast enough.
    /// </summary>
    /// <param name="plan">The execution plan.</param>
    /// <returns><see langword="true"/> if the plan needs the card.</returns>
    internal static bool IsForTheCard(PlaybackExecutionPlan plan)
        => plan.Transforms.Contains(TransformKind.TranscodeVideo) && CodecsForTheCard.Any(codec => Is(plan.VideoCodec, codec));

    /// <summary>
    /// Determines whether an amplifier takes a codec as it is.
    /// </summary>
    /// <param name="audioCodec">The audio codec.</param>
    /// <returns><see langword="true"/> for a codec of <see cref="CodecsForAnAmplifier"/>.</returns>
    internal static bool IsForAnAmplifier(string? audioCodec)
        => CodecsForAnAmplifier.Any(codec => Is(audioCodec, codec));

    private static bool IsInHlsSegments(PlaybackExecutionPlan plan)
        => plan.Protocol == StreamingProtocol.Hls && (Is(plan.Container, "mp4") || Is(plan.Container, "ts"));

    private static bool NamesItsCodecs(PlaybackExecutionPlan plan)
        => (plan.VideoStreamIndex is null || !string.IsNullOrEmpty(plan.VideoCodec))
            && (plan.AudioStreamIndex is null || !string.IsNullOrEmpty(plan.AudioCodec));

    private static bool Is(string? value, string expected)
        => string.Equals(value, expected, StringComparison.OrdinalIgnoreCase);
}
