using System.Collections.Generic;
using Tesserafin.Controller.MediaEncoding;
using Tesserafin.Controller.Streaming;
using Tesserafin.Model.Dlna;
using Tesserafin.Model.Dto;
using Tesserafin.Model.Entities;
using Xunit;

namespace Tesserafin.Controller.Tests.MediaEncoding;

public class StreamMappingTests
{
    private const string MoviePath = "/media/movie.mkv";

    private static MediaStream Video(int index = 0) => new() { Index = index, Type = MediaStreamType.Video, Codec = "h264", Path = MoviePath };

    private static MediaStream Audio(int index, int? channels = 2, string path = MoviePath, bool external = false)
        => new() { Index = index, Type = MediaStreamType.Audio, Codec = "aac", Channels = channels, Path = path, IsExternal = external };

    private static EncodingJobInfo State(List<MediaStream> streams, MediaStream? video, MediaStream? audio, MediaStream? subtitle = null, SubtitleDeliveryMethod method = SubtitleDeliveryMethod.Drop)
        => new(TranscodingJobType.Hls)
        {
            MediaSource = new MediaSourceInfo { Container = "mkv", MediaStreams = streams },
            VideoStream = video,
            AudioStream = audio,
            SubtitleStream = subtitle,
            SubtitleDeliveryMethod = method,
            BaseRequest = new VideoRequestDto(),
            IsVideoRequest = true,
            IsInputVideo = true,
        };

    [Fact]
    public void Map_WithoutMediaInfo_OnlyDropsSubtitles()
        => Assert.Equal("-sn", StreamMapping.Map(State([], null, null)));

    [Fact]
    public void Map_WithAnUnknownVideoIndex_OnlyDropsSubtitles()
        => Assert.Equal("-sn", StreamMapping.Map(State([], Video(-1), null)));

    [Fact]
    public void Map_WithoutAudio_UnmapsAudio()
    {
        var video = Video();

        Assert.Equal("-map 0:0 -map -0:a -map -0:s", StreamMapping.Map(State([video], video, null)));
    }

    [Fact]
    public void Map_ExternalAudio_IsTheSecondInput()
    {
        var video = Video();
        var external = Audio(1, path: "/media/movie.fr.aac", external: true);

        Assert.Equal("-map 0:0 -map 1:0 -map -0:s", StreamMapping.Map(State([video, external], video, external)));
    }

    [Fact]
    public void Map_ExternalAudio_FollowsAnEmbeddedExternalSubtitleInput()
    {
        var video = Video();
        var external = Audio(1, path: "/media/movie.fr.aac", external: true);
        var subtitle = new MediaStream { Index = 2, Type = MediaStreamType.Subtitle, Codec = "srt", IsExternal = true, Path = "/media/movie.fr.srt" };

        Assert.Equal(
            "-map 0:0 -map 2:0 -map 1:0",
            StreamMapping.Map(State([video, external, subtitle], video, external, subtitle, SubtitleDeliveryMethod.Embed)));
    }

    [Fact]
    public void Map_HlsSubtitles_AreNotMuxed()
    {
        var video = Video();
        var audio = Audio(1);
        var subtitle = new MediaStream { Index = 2, Type = MediaStreamType.Subtitle, Codec = "srt", Path = MoviePath };

        Assert.EndsWith(" -map -0:s", StreamMapping.Map(State([video, audio, subtitle], video, audio, subtitle, SubtitleDeliveryMethod.Hls)), System.StringComparison.Ordinal);
    }

    [Fact]
    public void Map_BurntInExternalGraphicalSubtitle_IsTheSecondInput()
    {
        var video = Video();
        var audio = Audio(1);
        var subtitle = new MediaStream { Index = 2, Type = MediaStreamType.Subtitle, Codec = "PGSSUB", IsExternal = true, Path = "/media/movie.sup" };

        Assert.Equal(
            "-map 0:0 -map 0:1 -map 1:0 -sn",
            StreamMapping.Map(State([video, audio, subtitle], video, audio, subtitle, SubtitleDeliveryMethod.Encode)));
    }

    [Theory]
    [InlineData("-filter_complex \"[0:2]scale,[0:0]overlay\"", "-map -0:0 ")]
    [InlineData("-vf \"scale=1280:-2\"", "")]
    public void UnmapFilteredVideo_OnlyForAComplexFiltergraph(string filters, string expected)
    {
        var video = Video();

        Assert.Equal(expected, StreamMapping.UnmapFilteredVideo(State([video], video, null), filters));
    }

    [Fact]
    public void FindInputIndex_SkipsStreamsOfOtherFiles()
    {
        var video = Video();
        var external = Audio(1, path: "/media/movie.fr.aac", external: true);
        var audio = Audio(2);

        Assert.Equal(1, StreamMapping.FindInputIndex([video, external, audio], audio));
        Assert.Equal(0, StreamMapping.FindInputIndex([video, external, audio], external));
        Assert.Equal(-1, StreamMapping.FindInputIndex([video], audio));
    }

    [Fact]
    public void Select_ReturnsTheRequestedStream()
    {
        var streams = new List<MediaStream> { Video(), Audio(1), Audio(2) };

        Assert.Same(streams[2], StreamMapping.Select(streams, 2, MediaStreamType.Audio));
    }

    [Fact]
    public void Select_FallsBackToTheFirstAudioWithChannels()
    {
        var silent = Audio(1, channels: null);
        var streams = new List<MediaStream> { Video(), silent, Audio(2) };

        Assert.Same(streams[2], StreamMapping.Select(streams, 9, MediaStreamType.Audio));
    }

    [Fact]
    public void Select_WithoutFallback_ReturnsNothing()
    {
        var streams = new List<MediaStream> { Video(), Audio(1) };

        Assert.Null(StreamMapping.Select(streams, null, MediaStreamType.Subtitle, false));
        Assert.Null(StreamMapping.Select(streams, 5, MediaStreamType.Audio, false));
    }
}
