using System;
using System.Collections.Generic;
using System.Linq;
using Tesserafin.MediaEncoding.Playback;
using Tesserafin.Playback.Decision;

namespace Tesserafin.Api.Models.PlaybackSessionDtos;

/// <summary>
/// Maps a <see cref="PlaybackSession"/> to the <see cref="PlaybackSessionResponse"/> its client reads.
/// </summary>
public static class PlaybackSessionResponseMapper
{
    /// <summary>
    /// Maps a session to its response: the engine's decision, as it was made.
    /// </summary>
    /// <param name="session">The session to map.</param>
    /// <returns>The mapped response.</returns>
    public static PlaybackSessionResponse Map(PlaybackSession session)
    {
        ArgumentNullException.ThrowIfNull(session);

        var decision = session.Plan.Decision;
        return new PlaybackSessionResponse(
            session.Id.Value,
            session.Request.Kind,
            decision.EngineVersion,
            decision.Method,
            decision.Output,
            decision.SelectedStreams,
            decision.Transforms,
            CodesOf(decision.Reasoning).Distinct().ToList(),
            session.CreatedAt,
            session.UpdatedAt,
            session.PlaybackAttemptId);
    }

    /// <summary>
    /// The codes of a reasoning tree, each node before its children.
    /// </summary>
    private static IEnumerable<ReasonCode> CodesOf(ReasonNode node)
        => node.Children.SelectMany(CodesOf).Prepend(node.Code);
}
