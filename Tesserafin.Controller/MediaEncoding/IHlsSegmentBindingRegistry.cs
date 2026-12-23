namespace Tesserafin.Controller.MediaEncoding;

/// <summary>
/// Tells whose job writes an output, for the routes that serve transcoded files.
/// </summary>
/// <remarks>
/// Apart from <see cref="ITranscodeManager"/>, whose job list answers: these routes need this and
/// nothing else. What the caller names only selects a job; what is returned is what that job knows.
/// </remarks>
public interface IHlsSegmentBindingRegistry
{
    /// <summary>
    /// Returns the binding for a playlist identifier, or <see langword="null"/> if no active job
    /// owns it.
    /// </summary>
    /// <param name="playlistId">The playlist identifier the route named.</param>
    /// <returns>The binding, or <see langword="null"/>.</returns>
    HlsSegmentBinding? ResolveByPlaylistId(string playlistId);

    /// <summary>
    /// Returns the binding of the HLS job that writes a given playlist, or <see langword="null"/>
    /// if no active job does. The path is a digest of the media path, the user agent, the device id
    /// and the play session id, all of which another caller can repeat.
    /// </summary>
    /// <param name="outputPath">The playlist path the controller resolved for the request.</param>
    /// <returns>The binding, or <see langword="null"/>.</returns>
    HlsSegmentBinding? ResolveByOutputPath(string outputPath);

    /// <summary>
    /// Returns the binding of the progressive job that writes a given output file, or
    /// <see langword="null"/> if no active progressive job does. A progressive job is never an HLS
    /// job, and <see cref="ResolveByOutputPath"/> selects HLS jobs only.
    /// </summary>
    /// <param name="outputPath">The output file the route resolved for the request.</param>
    /// <returns>The binding, or <see langword="null"/>.</returns>
    HlsSegmentBinding? ResolveProgressiveByOutputPath(string outputPath);
}
