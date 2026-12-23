using System.Linq;
using Tesserafin.MediaEncoding.Playback;
using Tesserafin.Model.Dto;
using Tesserafin.Model.Entities;
using Tesserafin.Model.MediaInfo;
using Xunit;

namespace Tesserafin.MediaEncoding.Tests.Playback;

/// <summary>
/// What the engine reads of a media source: its streams by kind, and the values the server names otherwise.
/// </summary>
public sealed class MediaSourceSnapshotsTests
{
    private static MediaSourceInfo Film(string subtitle = "srt", string? colorTransfer = null) => new()
    {
        Id = "film",
        Container = "mkv",
        Protocol = MediaProtocol.File,
        SupportsDirectPlay = true,
        SupportsDirectStream = false,
        SupportsTranscoding = true,
        MediaStreams =
        [
            new MediaStream { Type = MediaStreamType.Video, Index = 0, Codec = "h264", AverageFrameRate = 23.976f, ColorTransfer = colorTransfer },
            new MediaStream { Type = MediaStreamType.Audio, Index = 1, Codec = "aac" },
            new MediaStream { Type = MediaStreamType.Subtitle, Index = 2, Codec = subtitle },
        ],
    };

    [Fact]
    public void Sorts_the_streams_by_kind()
    {
        var snapshot = Film().ToSnapshot();

        Assert.Equal(0, Assert.Single(snapshot.VideoStreams).Index);
        Assert.Equal(1, Assert.Single(snapshot.AudioStreams).Index);
        Assert.Equal(2, Assert.Single(snapshot.SubtitleStreams).Index);
    }

    [Theory]
    [InlineData(null, "SDR")]
    [InlineData("smpte2084", "HDR10")]
    public void Names_the_range_of_a_video(string? colorTransfer, string expected)
        => Assert.Equal(expected, Film(colorTransfer: colorTransfer).ToSnapshot().VideoStreams.Single().VideoRange);

    [Fact]
    public void Takes_the_average_frame_rate_when_the_real_one_is_unknown()
        => Assert.Equal(23.976, Film().ToSnapshot().VideoStreams.Single().Framerate!.Value, precision: 3);

    [Theory]
    [InlineData("srt", "srt")]
    [InlineData("webvtt", "vtt")]
    public void Names_a_subtitle_format_as_clients_do(string codec, string expected)
        => Assert.Equal(expected, Film(codec).ToSnapshot().SubtitleStreams.Single().Format);

    [Fact]
    public void Keeps_what_the_source_supports()
    {
        var snapshot = Film().ToSnapshot();

        Assert.True(snapshot.SupportsDirectPlay);
        Assert.False(snapshot.SupportsDirectStream);
        Assert.True(snapshot.SupportsTranscoding);
    }
}
