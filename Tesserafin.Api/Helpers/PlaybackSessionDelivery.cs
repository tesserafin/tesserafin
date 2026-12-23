using Tesserafin.MediaEncoding.Playback;

namespace Tesserafin.Api.Helpers;

/// <summary>
/// A delivery decision and, when granted, the session to serve.
/// </summary>
/// <param name="Outcome">The decision.</param>
/// <param name="Session">The session, when granted.</param>
public sealed record PlaybackSessionDelivery(PlaybackSessionDeliveryOutcome Outcome, PlaybackSession? Session = null)
{
    /// <summary>Gets the refusal for anything not servable under the names the caller sent.</summary>
    public static PlaybackSessionDelivery NotFound { get; } = new(PlaybackSessionDeliveryOutcome.NotFound);

    /// <summary>Gets the refusal for a session that is not the caller's.</summary>
    public static PlaybackSessionDelivery Forbidden { get; } = new(PlaybackSessionDeliveryOutcome.Forbidden);
}
