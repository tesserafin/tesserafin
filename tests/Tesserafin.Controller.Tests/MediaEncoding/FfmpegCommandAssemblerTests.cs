using System;
using System.Collections.Generic;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Tesserafin.Common.Configuration;
using Tesserafin.Controller.IO;
using Tesserafin.Controller.Library;
using Tesserafin.Controller.MediaEncoding;
using Tesserafin.Controller.Streaming;
using Tesserafin.Model.Configuration;
using Tesserafin.Model.Dlna;
using Tesserafin.Model.Dto;
using Tesserafin.Model.Entities;
using Tesserafin.Model.MediaInfo;
using Xunit;
using IConfiguration = Microsoft.Extensions.Configuration.IConfiguration;

namespace Tesserafin.Controller.Tests.MediaEncoding;

/// <summary>
/// The order and muxer options of the complete HLS and progressive commands.
/// </summary>
public sealed class FfmpegCommandAssemblerTests
{
    private const string Input = "file:\"/media/movie.mkv\"";

    [Fact]
    public void BuildHls_TsEvent_PlacesInputMapCodecsAndMuxerInOrder()
    {
        var (assembler, _) = Create(new Version(7, 1));
        var state = CopyState("ts");

        var line = assembler.BuildHls(state, new EncodingOptions { MaxMuxingQueueSize = 64 }, "/transcodes/abc.m3u8", isEventPlaylist: true, startNumber: 0).ArgumentLine;

        AssertInOrder(
            line,
            "-i " + Input,
            "-map_metadata -1 -map_chapters -1 -threads ",
            "-codec:v:0 copy",
            " -start_at_zero",
            " -flags -global_header",
            "-codec:a:0 copy",
            "-copyts -avoid_negative_ts disabled -max_muxing_queue_size 128 -f hls -max_delay 5000000 -hls_time 6 -hls_segment_type mpegts -start_number 0",
            " -hls_base_url \"hls/abc/\"",
            " -hls_segment_filename \"/transcodes/abc%d.ts\"",
            "-hls_playlist_type event -hls_list_size 0",
            "-y \"/transcodes/abc.m3u8\"");
        Assert.DoesNotContain("movflags", line, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(7, 1, "-hls_segment_options movflags=+frag_discont")]
    [InlineData(4, 4, "-hls_ts_options movflags=+frag_discont")]
    public void BuildHls_Fmp4Vod_NamesTheInitSegmentAndTheSegmentOptionsOfTheVersion(int major, int minor, string segmentOptions)
    {
        var (assembler, _) = Create(new Version(major, minor));
        var state = CopyState("mp4");

        var line = assembler.BuildHls(state, new EncodingOptions(), "/transcodes/abc.m3u8", isEventPlaylist: false, startNumber: 12).ArgumentLine;

        Assert.Contains("-hls_segment_type fmp4 -hls_fmp4_init_filename \"", line, StringComparison.Ordinal);
        Assert.Contains("abc-1.mp4\"", line, StringComparison.Ordinal);
        Assert.Contains("-start_number 12 -hls_segment_filename \"/transcodes/abc%d.mp4\"", line, StringComparison.Ordinal);
        Assert.Contains("-hls_playlist_type vod -hls_list_size 0 " + segmentOptions, line, StringComparison.Ordinal);
        Assert.DoesNotContain("-hls_base_url", line, StringComparison.Ordinal);
        Assert.DoesNotContain("-global_header", line, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildHls_EscapesQuotesInOutputPaths()
    {
        var (assembler, _) = Create(new Version(7, 1));

        var line = assembler.BuildHls(CopyState("ts"), new EncodingOptions(), "/trans\"codes/abc.m3u8", isEventPlaylist: false, startNumber: 0).ArgumentLine;

        Assert.Contains("-hls_segment_filename \"/trans\\\"codes/abc%d.ts\"", line, StringComparison.Ordinal);
        Assert.EndsWith("-y \"/trans\\\"codes/abc.m3u8\"", line, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildHls_AudioOnly_DropsVideoAndMapsNothing()
    {
        var (assembler, _) = Create(new Version(7, 1));
        var state = CopyState("ts");
        state.Request = new StreamingRequestDto { SegmentContainer = "ts", SegmentLength = 6 };

        var line = assembler.BuildHls(state, new EncodingOptions(), "/transcodes/abc.m3u8", isEventPlaylist: false, startNumber: 0).ArgumentLine;

        Assert.Contains("-vn -acodec copy", line, StringComparison.Ordinal);
        Assert.DoesNotContain("-codec:v:0", line, StringComparison.Ordinal);
        Assert.DoesNotContain("-map 0:", line, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildHls_UsesTheEncoderPathAndTheConfiguredMuxingQueue()
    {
        var (assembler, encoder) = Create(new Version(7, 1));
        encoder.Setup(x => x.EncoderPath).Returns("/usr/lib/tesserafin-ffmpeg/ffmpeg");

        var command = assembler.BuildHls(CopyState("ts"), new EncodingOptions { MaxMuxingQueueSize = 4096 }, "/transcodes/abc.m3u8", false, 0);

        Assert.Equal("/usr/lib/tesserafin-ffmpeg/ffmpeg", command.Executable);
        Assert.Contains("-max_muxing_queue_size 4096 ", command.ArgumentLine, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildProgressiveAudio_PlacesCodecOptionsBetweenInputAndId3Tags()
    {
        var (assembler, _) = Create(new Version(7, 1));
        var audio = new MediaStream { Index = 0, Type = MediaStreamType.Audio, Codec = "flac", SampleRate = 96000, Channels = 2 };
        var state = new EncodingJobInfo(TranscodingJobType.Progressive)
        {
            MediaSource = new MediaSourceInfo
            {
                Container = "flac",
                MediaStreams = new List<MediaStream> { audio },
                Path = "/media/track.flac",
                Protocol = MediaProtocol.File,
            },
            AudioStream = audio,
            OutputAudioCodec = "mp3",
            OutputContainer = "m4a",
            BaseRequest = new VideoRequestDto { AudioCodec = "mp3", AudioBitRate = 192000, MaxAudioChannels = 2 },
            IsVideoRequest = false,
            IsInputVideo = false,
        };

        var line = assembler.BuildProgressiveAudio(state, new EncodingOptions(), "/out/track.m4a").ArgumentLine;

        AssertInOrder(
            line,
            "-i " + Input,
            " -threads ",
            " -vn ",
            "-acodec libmp3lame",
            "-movflags empty_moov+delay_moov",
            " -id3v2_version 3 -write_id3v1 1 -y \"/out/track.m4a\"");
    }

    private static void AssertInOrder(string line, params string[] parts)
    {
        var position = 0;
        foreach (var part in parts)
        {
            var found = line.IndexOf(part, position, StringComparison.Ordinal);
            Assert.True(found >= 0, $"'{part}' missing after position {position} in:\n{line}");
            position = found + part.Length;
        }
    }

    private static StreamState CopyState(string segmentContainer)
    {
        var video = new MediaStream { Index = 0, Type = MediaStreamType.Video, Codec = "h264", NalLengthSize = "0", IsDefault = true };
        var audio = new MediaStream { Index = 1, Type = MediaStreamType.Audio, Codec = "aac", Channels = 2, IsDefault = true };

        return new StreamState(Mock.Of<IMediaSourceManager>(), TranscodingJobType.Hls, Mock.Of<ITranscodeManager>())
        {
            MediaSource = new MediaSourceInfo
            {
                Container = "mkv",
                Path = "/media/movie.mkv",
                Protocol = MediaProtocol.File,
                MediaStreams = new List<MediaStream> { video, audio },
            },
            VideoStream = video,
            AudioStream = audio,
            OutputVideoCodec = "copy",
            OutputAudioCodec = "copy",
            Request = new VideoRequestDto { SegmentContainer = segmentContainer, SegmentLength = 6 },
            IsVideoRequest = true,
            IsInputVideo = true,
            MediaPath = "/media/movie.mkv",
        };
    }

    private static (FfmpegCommandAssembler Assembler, Mock<IMediaEncoder> Encoder) Create(Version encoderVersion)
    {
        var mediaEncoder = new Mock<IMediaEncoder>();
        mediaEncoder.Setup(x => x.GetInputPathArgument(It.IsAny<EncodingJobInfo>())).Returns(Input);
        mediaEncoder.Setup(x => x.EncoderVersion).Returns(encoderVersion);
        mediaEncoder.Setup(x => x.EncoderPath).Returns("ffmpeg");

        var helper = new EncodingHelper(
            Mock.Of<IApplicationPaths>(),
            mediaEncoder.Object,
            Mock.Of<ISubtitleEncoder>(),
            Mock.Of<IConfiguration>(),
            Mock.Of<IConfigurationManager>(),
            Mock.Of<IPathManager>());

        return (new FfmpegCommandAssembler(helper, mediaEncoder.Object, NullLogger<FfmpegCommandAssembler>.Instance), mediaEncoder);
    }
}
