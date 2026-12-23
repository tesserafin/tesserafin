using System;
using System.Linq;
using Tesserafin.Model.Session;
using Tesserafin.Playback.Decision;
using Tesserafin.Playback.Execution;

namespace Tesserafin.MediaEncoding.Playback;

/// <summary>
/// How a session plays its item.
/// </summary>
/// <param name="Decision">What the engine decided, and why: what the client is told.</param>
/// <param name="Execution">What this server does for it: what the media routes of the session serve.</param>
public sealed record PlaybackPlan(PlaybackDecision Decision, PlaybackExecutionPlan Execution)
{
    /// <summary>
    /// Gets why the source is not played as it is, in the terms the dashboard shows for a job. Nothing is
    /// decided from it.
    /// </summary>
    public TranscodeReason TranscodeReasons => Execution.Method switch
    {
        PlaybackMethod.DirectPlay => 0,
        PlaybackMethod.Remux => TranscodeReason.ContainerNotSupported,
        _ => RejectionsOf(Decision.Reasoning),
    };

    /// <summary>
    /// Every rejection the engine recorded whose code has a <see cref="TranscodeReason"/> of the same name.
    /// </summary>
    private static TranscodeReason RejectionsOf(ReasonNode node)
    {
        TranscodeReason own = 0;
        if (node.Outcome == ReasonOutcome.Rejected)
        {
            _ = Enum.TryParse(node.Code.ToString(), out own);
        }

        return node.Children.Aggregate(own, (reasons, child) => reasons | RejectionsOf(child));
    }
}
