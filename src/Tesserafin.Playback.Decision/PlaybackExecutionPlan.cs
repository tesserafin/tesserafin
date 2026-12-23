using System;
using System.Collections.Generic;

namespace Tesserafin.Playback.Decision;

/// <summary>
/// What a session executes: the method, the source and its streams, the output, and the transforms that lead
/// there. It is copied from a <see cref="PlaybackDecision"/>, and nothing is decided again.
/// </summary>
/// <param name="Method">The playback method the decision selected.</param>
/// <param name="SourceId">The identifier of the media source selected for playback.</param>
/// <param name="Container">The target output container.</param>
/// <param name="Protocol">The transport protocol this output is delivered over.</param>
/// <param name="VideoStreamIndex">
/// The selected video stream index, or <see langword="null"/> when no video stream was selected
/// (for example, audio-only playback).
/// </param>
/// <param name="VideoCodec">
/// The target video codec (the source codec unchanged for Direct Play/Remux, or the transcode
/// target), or <see langword="null"/> when no video stream was selected.
/// </param>
/// <param name="VideoBitrate">The target video stream's bitrate ceiling, or <see langword="null"/> if not applicable/unbounded.</param>
/// <param name="Resolution">The target output resolution, or <see langword="null"/> if not applicable/unchanged.</param>
/// <param name="VideoRange">The target output video range type, or <see langword="null"/> if not applicable/unchanged.</param>
/// <param name="AudioStreamIndex">
/// The selected audio stream index, or <see langword="null"/> when no audio stream was selected.
/// </param>
/// <param name="AudioCodec">
/// The target audio codec (the source codec unchanged for Direct Play/Remux, or the transcode
/// target), or <see langword="null"/> when no audio stream was selected.
/// </param>
/// <param name="AudioBitrate">The target audio stream's bitrate ceiling, or <see langword="null"/> if not applicable/unbounded.</param>
/// <param name="AudioChannels">The target output audio channel count, or <see langword="null"/> if not applicable/unchanged.</param>
/// <param name="TotalBitrate">The output's overall bitrate ceiling, or <see langword="null"/> if not applicable/unbounded.</param>
/// <param name="SubtitleStreamIndex">The selected subtitle stream index, or <see langword="null"/> if no subtitle was selected.</param>
/// <param name="SubtitleDelivery">How the selected subtitle is delivered to the client, or <see langword="null"/> if no subtitle was selected.</param>
/// <param name="SubtitleFormat">The format the client will actually receive the selected subtitle in, or <see langword="null"/> if no subtitle was selected.</param>
/// <param name="Transforms">The transformations the pipeline must perform to realize this plan.</param>
public sealed record PlaybackExecutionPlan(
    PlaybackMethod Method,
    string SourceId,
    string Container,
    StreamingProtocol Protocol,
    int? VideoStreamIndex,
    string? VideoCodec,
    int? VideoBitrate,
    Resolution? Resolution,
    string? VideoRange,
    int? AudioStreamIndex,
    string? AudioCodec,
    int? AudioBitrate,
    int? AudioChannels,
    int? TotalBitrate,
    int? SubtitleStreamIndex,
    SubtitleDeliveryMethod? SubtitleDelivery,
    string? SubtitleFormat,
    IReadOnlyList<TransformKind> Transforms)
{
    /// <summary>
    /// Takes the plan out of a decision.
    /// </summary>
    /// <param name="decision">The decision of the engine.</param>
    /// <returns>The plan, or <see langword="null"/> when the decision leaves nothing to execute: it is not viable, selects no stream, or names no container.</returns>
    public static PlaybackExecutionPlan? From(PlaybackDecision decision)
    {
        ArgumentNullException.ThrowIfNull(decision);

        var streams = decision.SelectedStreams;
        var output = decision.Output;
        if (!decision.IsViable || (streams.Video is null && streams.Audio is null) || string.IsNullOrEmpty(output.Container))
        {
            return null;
        }

        return new PlaybackExecutionPlan(
            Method: decision.Method,
            SourceId: decision.SelectedSource,
            Container: output.Container,
            Protocol: output.Protocol,
            VideoStreamIndex: streams.Video,
            VideoCodec: output.VideoCodec,
            VideoBitrate: output.VideoBitrate,
            Resolution: output.Resolution,
            VideoRange: output.VideoRange,
            AudioStreamIndex: streams.Audio,
            AudioCodec: output.AudioCodec,
            AudioBitrate: output.AudioBitrate,
            AudioChannels: output.AudioChannels,
            TotalBitrate: output.TotalBitrate,
            SubtitleStreamIndex: streams.Subtitle?.Index,
            SubtitleDelivery: streams.Subtitle?.Delivery,
            SubtitleFormat: output.SubtitleFormat,
            Transforms: decision.Transforms);
    }
}
