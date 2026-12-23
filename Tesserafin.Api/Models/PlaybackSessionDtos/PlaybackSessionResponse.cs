using System;
using System.Collections.Generic;
using Tesserafin.Playback.Decision;

namespace Tesserafin.Api.Models.PlaybackSessionDtos;

/// <summary>
/// A playback session as its client sees it: what the server decided to deliver, and why.
/// </summary>
/// <param name="Id">The session identifier.</param>
/// <param name="Kind">Whether this is an audio or video session.</param>
/// <param name="DecisionVersion">The version of the decision engine that planned this session.</param>
/// <param name="Method">The chosen playback method.</param>
/// <param name="Output">The shape of the output the client will receive.</param>
/// <param name="SelectedStreams">The streams selected for playback.</param>
/// <param name="Transforms">What the server does to the source to produce the output.</param>
/// <param name="Reasons">
/// The codes of the reasons behind this decision, as a flat list. They never carry a file path, a token or
/// an FFmpeg argument.
/// </param>
/// <param name="CreatedAt">When the session was first created.</param>
/// <param name="UpdatedAt">When the session was last created or replaced.</param>
/// <param name="PlaybackAttemptId">
/// The attempt id the client sent when it created or last re-planned this session, or
/// <see langword="null"/> when it sent none.
/// </param>
public sealed record PlaybackSessionResponse(
    Guid Id,
    MediaKind Kind,
    int DecisionVersion,
    PlaybackMethod Method,
    OutputSpec Output,
    SelectedStreams SelectedStreams,
    IReadOnlyList<TransformKind> Transforms,
    IReadOnlyList<ReasonCode> Reasons,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    string? PlaybackAttemptId = null)
{
    /// <summary>
    /// The sentinel <see cref="DecisionVersion"/> for sessions whose response was projected from
    /// the legacy planner rather than an authoritative v2 decision — either because no
    /// <c>V2PlanRecord</c> is retained for the session, or one is retained but its decision is not
    /// viable (PR115a: v2 was authoritative for the planning call but produced nothing executable,
    /// so the response must not claim v2 authorship it did not deliver on). Deliberately distinct
    /// from any real <c>PlaybackDecision.EngineVersion</c> value (which starts at 1, per
    /// <see cref="PlaybackDecision"/>'s own invariant), so a client can tell a legacy-sourced
    /// decision apart from a real v2 one.
    /// </summary>
    public const int LegacyDecisionVersion = 0;
}
