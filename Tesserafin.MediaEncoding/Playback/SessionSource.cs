using System;
using Tesserafin.Model.Dto;
using Tesserafin.Model.Entities;
using Tesserafin.Model.MediaInfo;

namespace Tesserafin.MediaEncoding.Playback;

/// <summary>
/// The kinds of media source a playback session reads. Only a single local file can go to the client as
/// it is. The server reads the others itself, and remuxes or transcodes them.
/// </summary>
public static class SessionSource
{
    /// <summary>
    /// Determines whether a source is a single local file: no remote or live source, no disc, nothing
    /// that must be opened first.
    /// </summary>
    /// <param name="source">The media source.</param>
    /// <returns><see langword="true"/> if the source is a local file.</returns>
    public static bool IsLocalFile(MediaSourceInfo? source)
        => IsLocal(source) && source is { IsoType: null, VideoType: null or VideoType.VideoFile };

    /// <summary>
    /// Determines whether a source is a DVD or Blu-ray folder, read as the concatenation of its title
    /// files.
    /// </summary>
    /// <param name="source">The media source.</param>
    /// <returns><see langword="true"/> if the source is a local DVD or Blu-ray folder.</returns>
    public static bool IsLocalDisc(MediaSourceInfo? source)
        => IsLocal(source) && source is { IsoType: null, VideoType: VideoType.Dvd or VideoType.BluRay };

    /// <summary>
    /// Determines whether a source is a DVD or Blu-ray image whose kind the library scan recognised,
    /// read with the <c>dvdvideo</c> demuxer or the <c>bluray</c> protocol.
    /// </summary>
    /// <param name="source">The media source.</param>
    /// <returns><see langword="true"/> if the source is a local DVD or Blu-ray image.</returns>
    public static bool IsLocalDiscImage(MediaSourceInfo? source)
        => IsLocal(source) && source is { IsoType: IsoType.Dvd or IsoType.BluRay, VideoType: null or VideoType.Iso };

    /// <summary>
    /// Determines whether a source is a remote file read over HTTP (a remote url, a <c>.strm</c>
    /// target). Its duration is known, so the server can seek in it.
    /// </summary>
    /// <param name="source">The media source.</param>
    /// <returns><see langword="true"/> if the source is a seekable remote file.</returns>
    public static bool IsSeekableRemote(MediaSourceInfo? source)
        => source is { Protocol: MediaProtocol.Http, RequiresOpening: false, IsInfiniteStream: false, RunTimeTicks: > 0 }
            && string.IsNullOrEmpty(source.LiveStreamId)
            && Uri.TryCreate(source.Path, UriKind.Absolute, out var url)
            && (url.Scheme == Uri.UriSchemeHttp || url.Scheme == Uri.UriSchemeHttps);

    /// <summary>
    /// Determines whether a source is the tuner stream a session opened.
    /// </summary>
    /// <param name="source">The media source.</param>
    /// <param name="liveStreamId">The live stream the session holds.</param>
    /// <returns><see langword="true"/> if the source is that stream.</returns>
    public static bool IsHeldLiveStream(MediaSourceInfo? source, string? liveStreamId)
        => source is not null
            && !string.IsNullOrEmpty(liveStreamId)
            && string.Equals(source.LiveStreamId, liveStreamId, StringComparison.Ordinal);

    private static bool IsLocal(MediaSourceInfo? source)
        => source is { Protocol: MediaProtocol.File, IsRemote: false, IsInfiniteStream: false, RequiresOpening: false }
            && string.IsNullOrEmpty(source.LiveStreamId)
            && !string.IsNullOrEmpty(source.Path);
}
