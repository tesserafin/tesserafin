using System;
using System.Globalization;
using Tesserafin.MediaEncoding.Playback;
using Tesserafin.Model.Net;
using Tesserafin.Playback.Decision;
using Tesserafin.Playback.Execution;

namespace Tesserafin.Api.Models.PlaybackSessionDtos;

/// <summary>
/// Tells a client where the stream of its session is: the session's file route for a direct play, its
/// progressive or HLS route for a remux or a transcode. The url carries no encoding parameter, which the
/// routes read from the plan, and no credential: the client adds its own <c>playbackCapability</c>
/// (scope <c>Media</c> for the stream, <c>Subtitles</c> for a subtitle beside it).
/// </summary>
public static class PlaybackSessionStreamMapper
{
    /// <summary>
    /// Maps a session to the descriptor of its stream.
    /// </summary>
    /// <param name="session">The session.</param>
    /// <returns>The descriptor.</returns>
    public static PlaybackSessionStreamDescriptor Map(PlaybackSession session)
    {
        ArgumentNullException.ThrowIfNull(session);

        var plan = session.Plan.Execution;
        var item = session.Request.ItemId.ToString("N", CultureInfo.InvariantCulture);
        var source = Uri.EscapeDataString(plan.SourceId);
        var binding = FormattableString.Invariant(
            $"itemId={item}&mediaSourceId={source}&playSessionId={Uri.EscapeDataString(session.PlaySessionId ?? string.Empty)}");

        if (plan.Method != PlaybackMethod.DirectPlay && plan.Protocol == StreamingProtocol.Http)
        {
            // One HTTP stream in the plan's container, for a client that declares no HLS output.
            var container = Uri.EscapeDataString(plan.Container);
            return new PlaybackSessionStreamDescriptor(
                FormattableString.Invariant($"/Playback/Sessions/{session.Id}/Progressive.{container}?{binding}"),
                StreamingProtocol.Http,
                SubtitleUrl(item, source, plan),
                plan.Container,
                MimeTypes.GetMimeType("." + plan.Container, null));
        }

        if (plan.Method != PlaybackMethod.DirectPlay)
        {
            // Container is the segment container the client declared (fMP4 or MPEG-TS); the
            // resource itself is the media playlist.
            return new PlaybackSessionStreamDescriptor(
                FormattableString.Invariant($"/Playback/Sessions/{session.Id}/Hls/{(session.Request.LiveStreamId is null ? "main" : "live")}.m3u8?{binding}"),
                StreamingProtocol.Hls,
                SubtitleUrl(item, source, plan),
                plan.Container,
                MimeTypes.GetMimeType("playlist.m3u8"));
        }

        return new PlaybackSessionStreamDescriptor(
            FormattableString.Invariant($"/Playback/Sessions/{session.Id}/File?{binding}"),
            StreamingProtocol.Http,
            SubtitleUrl(item, source, plan),
            plan.Container,
            string.IsNullOrEmpty(plan.Container) ? null : MimeTypes.GetMimeType("." + plan.Container, null));
    }

    private static string? SubtitleUrl(string item, string source, PlaybackExecutionPlan plan)
    {
        if (plan.SubtitleDelivery != SubtitleDeliveryMethod.External
            || plan.SubtitleStreamIndex is not int index
            || index < 0
            || string.IsNullOrEmpty(plan.SubtitleFormat))
        {
            return null;
        }

        return FormattableString.Invariant(
            $"/Videos/{item}/{source}/Subtitles/{index}/0/Stream.{Uri.EscapeDataString(plan.SubtitleFormat)}");
    }
}
