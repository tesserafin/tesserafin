using System;

namespace Tesserafin.Controller.MediaEncoding;

/// <summary>
/// Whose transcoding job writes an HLS playlist and its segments, or a progressive output.
/// </summary>
/// <remarks>
/// The transcode folder is flat, and the names in it derive from what a client sends: a route must
/// not work out from a request whose file it is about to serve. It selects a job and compares the
/// caller with this. Owner and device come from the validated credential of the request that
/// started the job, never from a query parameter.
///
/// A binding exists as long as its job is active. Files can outlive the job; nobody gets those.
/// </remarks>
/// <param name="PlaylistId">The job's own playlist identifier: the output file name without its extension. ffmpeg names every segment of the job with this as its prefix.</param>
/// <param name="UserId">The user the job was started for, from the validated principal of the request that started it. <see cref="System.Guid.Empty"/> means no resolvable owner, and such a job is reachable by nobody.</param>
/// <param name="DeviceId">The device the job was started from, from that same validated token's device claim rather than from the query parameter of the same name.</param>
/// <param name="ItemId">The item the job was started for.</param>
/// <param name="MediaSourceId">The media source the job was started for.</param>
/// <param name="PlaySessionId">The play session the job belongs to.</param>
/// <param name="CanonicalRoot">The canonicalized directory the job's files live in.</param>
/// <param name="CanonicalPlaylistPath">The canonicalized path of the job's own output playlist.</param>
/// <param name="Generation">A number that increases with every job the process starts, so a re-used playlist identifier is still distinguishable.</param>
public sealed record HlsSegmentBinding(
    string PlaylistId,
    Guid UserId,
    string? DeviceId,
    Guid ItemId,
    string? MediaSourceId,
    string? PlaySessionId,
    string CanonicalRoot,
    string CanonicalPlaylistPath,
    long Generation);
