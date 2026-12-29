using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Tesserafin.Controller.Streaming;
using Tesserafin.Model.Configuration;
using Tesserafin.Model.Dto;
using Tesserafin.Model.Entities;

namespace Tesserafin.Controller.MediaEncoding;

/// <summary>
/// Builds the commands that show what the graphics card can do. They come from the same code as a
/// playback, on samples of a few kilobytes, so that a codec, a depth or a tone mapper is only
/// used once this very server has been seen to manage it.
/// </summary>
public static class HardwareTrials
{
    private static readonly Sample _h264 = new("h264.mkv", "h264", "yuv420p", "High");
    private static readonly Sample _hdr = new("hevc-hdr10.mkv", "hevc", "yuv420p10le", "Main 10", Hdr: true);

    private static readonly Sample[] _samples =
    [
        _h264,
        new("h264-10.mkv", "h264", "yuv420p10le", "High 10"),
        new("hevc.mkv", "hevc", "yuv420p", "Main"),
        new("hevc-10.mkv", "hevc", "yuv420p10le", "Main 10"),
        new("hevc-12.mkv", "hevc", "yuv420p12le", "Rext"),
        new("hevc-422-10.mkv", "hevc", "yuv422p10le", "Rext"),
        new("hevc-444.mkv", "hevc", "yuv444p", "Rext"),
        new("hevc-444-10.mkv", "hevc", "yuv444p10le", "Rext"),
        new("vp8.mkv", "vp8", "yuv420p", null),
        new("vp9.mkv", "vp9", "yuv420p", "Profile 0"),
        new("vp9-10.mkv", "vp9", "yuv420p10le", "Profile 2"),
        new("av1.mkv", "av1", "yuv420p", "Main"),
        new("av1-10.mkv", "av1", "yuv420p10le", "Main"),
        new("mpeg1.mkv", "mpeg1video", "yuv420p", null),
        new("mpeg2.mkv", "mpeg2video", "yuv420p", "Main"),
        new("mpeg4.mkv", "mpeg4", "yuv420p", "Simple Profile")
    ];

    /// <summary>
    /// Gets the names of the files that the trials read.
    /// </summary>
    public static IEnumerable<string> SampleNames => _samples.Append(_hdr).Select(sample => sample.Name);

    /// <summary>
    /// Builds one trial for each kind of video, and one for each better codec to encode to.
    /// </summary>
    /// <param name="helper">The helper of the server.</param>
    /// <param name="mediaEncoder">The encoder of the server.</param>
    /// <param name="options">The options, with the chosen card.</param>
    /// <param name="directory">Where the samples are.</param>
    /// <returns>The trials, without those that this kind of card is known not to do.</returns>
    public static IReadOnlyList<HardwareTrial> Codecs(EncodingHelper helper, IMediaEncoder mediaEncoder, EncodingOptions options, string directory)
    {
        ArgumentNullException.ThrowIfNull(helper);
        ArgumentNullException.ThrowIfNull(mediaEncoder);
        ArgumentNullException.ThrowIfNull(options);
        var assuming = helper.Assuming(HardwareVideoSupport.Everything);
        var trials = new List<HardwareTrial>();
        foreach (var sample in _samples)
        {
            var state = State(sample, "h264", directory);
            if (!assuming.Hardware.SelectDecoder(state, options).IsSoftware)
            {
                var input = HardwareVideoSupport.Input(sample.Codec, sample.PixelFormat);
                trials.Add(new HardwareTrial(input, Command(assuming, mediaEncoder, state, options), new HardwareVideoSupport { Inputs = [input] }));
            }
        }

        // H.264 is decoded by the processor here: whether the card decodes it is another question.
        var encoding = helper.Assuming(new HardwareVideoSupport { Outputs = HardwareVideoSupport.Everything.Outputs });
        foreach (var codec in HardwareVideoSupport.Everything.Outputs!.Order(StringComparer.Ordinal))
        {
            var state = State(_h264, codec, directory);
            if (encoding.SelectVideoEncoder(state, options).Device != HardwareAccelerationType.none)
            {
                trials.Add(new HardwareTrial("to " + codec, Command(encoding, mediaEncoder, state, options), new HardwareVideoSupport { Outputs = [codec] }));
            }
        }

        return trials;
    }

    /// <summary>
    /// Builds one trial for each way of converting HDR to SDR.
    /// </summary>
    /// <param name="helper">The helper of the server.</param>
    /// <param name="mediaEncoder">The encoder of the server.</param>
    /// <param name="options">The options, with the chosen card.</param>
    /// <param name="directory">Where the samples are.</param>
    /// <param name="proven">What the card is already known to do.</param>
    /// <returns>The trials, without the ways that this kind of card does not use.</returns>
    public static IReadOnlyList<HardwareTrial> ToneMapping(EncodingHelper helper, IMediaEncoder mediaEncoder, EncodingOptions options, string directory, HardwareVideoSupport proven)
    {
        ArgumentNullException.ThrowIfNull(helper);
        ArgumentNullException.ThrowIfNull(mediaEncoder);
        ArgumentNullException.ThrowIfNull(options);
        (string Name, ToneMappingSupport Way)[] ways =
        [
            ("HDR to SDR", new ToneMappingSupport(true, false, false, false)),
            ("HDR to SDR with Vulkan", new ToneMappingSupport(false, true, false, false)),
            ("HDR to SDR with the video processor of Intel", new ToneMappingSupport(false, false, true, false)),
            ("HDR to SDR with VideoToolbox", new ToneMappingSupport(false, false, false, true))
        ];
        var trials = new List<HardwareTrial>();
        foreach (var (name, way) in ways)
        {
            var assuming = helper.Assuming(proven with { ToneMapping = way });
            var state = State(_hdr, "h264", directory);
            if (assuming.KeepsSurface(state, options, assuming.Hardware.SelectDecoder(state, options)))
            {
                trials.Add(new HardwareTrial(name, Command(assuming, mediaEncoder, state, options), new HardwareVideoSupport { ToneMapping = way }));
            }
        }

        return trials;
    }

    private static FfmpegCommand Command(EncodingHelper helper, IMediaEncoder mediaEncoder, EncodingJobInfo state, EncodingOptions options)
    {
        var (input, video) = helper.BuildInput(state, options);
        // A decoder that gives up on a picture still ends with success, unless asked not to.
        var arguments = "-nostdin -hide_banner -v error -xerror " + input.ArgumentLine
            + " -map 0:0 -an -sn -codec:v:0 " + video.Encoder
            + helper.GetVideoQualityParam(state, video, options)
            + helper.GetVideoProcessingFilterParam(state, options, video)
            + " -f null -";
        return FfmpegCommand.FromArgumentLine(mediaEncoder.EncoderPath, arguments, input.EnvironmentVariables);
    }

    private static EncodingJobInfo State(Sample sample, string output, string directory)
    {
        var path = Path.Combine(directory, sample.Name);
        var video = new MediaStream
        {
            Index = 0,
            Type = MediaStreamType.Video,
            Codec = sample.Codec,
            Profile = sample.Profile,
            PixelFormat = sample.PixelFormat,
            BitDepth = sample.PixelFormat.Contains("10", StringComparison.Ordinal) ? 10 : sample.PixelFormat.Contains("12", StringComparison.Ordinal) ? 12 : 8,
            Width = 320,
            Height = 240,
            AverageFrameRate = 10,
            RealFrameRate = 10,
            ColorTransfer = sample.Hdr ? "smpte2084" : "bt709",
            ColorPrimaries = sample.Hdr ? "bt2020" : "bt709",
            ColorSpace = sample.Hdr ? "bt2020nc" : "bt709"
        };
        return new EncodingJobInfo(TranscodingJobType.Hls)
        {
            MediaPath = path,
            MediaSource = new MediaSourceInfo { Id = sample.Name, Path = path, Container = "mkv", MediaStreams = [video], VideoType = VideoType.VideoFile },
            VideoStream = video,
            VideoType = VideoType.VideoFile,
            IsVideoRequest = true,
            IsInputVideo = true,
            OutputVideoCodec = output,
            OutputContainer = "mp4",
            OutputVideoBitrate = 1000000,
            BaseRequest = new VideoRequestDto { VideoCodec = output }
        };
    }

    private sealed record Sample(string Name, string Codec, string PixelFormat, string? Profile, bool Hdr = false);
}
