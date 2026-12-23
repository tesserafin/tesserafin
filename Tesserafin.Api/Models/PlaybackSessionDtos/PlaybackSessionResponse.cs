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
    string? PlaybackAttemptId = null);
