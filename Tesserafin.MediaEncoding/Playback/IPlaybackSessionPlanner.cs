namespace Tesserafin.MediaEncoding.Playback;

/// <summary>
/// Decides how a session plays its item: as it is, copied into another container, or transcoded.
/// </summary>
public interface IPlaybackSessionPlanner
{
    /// <summary>
    /// Plans a session.
    /// </summary>
    /// <param name="request">What the client asks for.</param>
    /// <param name="refusal">Why there is no plan, when there is a reason to give the client.</param>
    /// <returns>The plan, or <see langword="null"/> when this server produces no output the client accepts.</returns>
    PlaybackPlan? Plan(PlaybackSessionRequest request, out PlaybackSessionRefusal refusal);
}
