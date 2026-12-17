using System;
using Moq;
using Tesserafin.Controller.MediaEncoding;
using Tesserafin.Model.Configuration;
using Tesserafin.Model.Dlna;
using Tesserafin.Model.Entities;
using Xunit;

namespace Tesserafin.Controller.Tests.MediaEncoding
{
    public class AudioEncodingArgumentsTests
    {
        private const string BothFilters = " -bsf:a noise=drop='lt(pts*tb\\,63.063)',aac_adtstoasc";
        private const string NoiseOnly = " -bsf:a noise=drop='lt(pts*tb\\,63.063)'";
        private const string AdtsOnly = " -bsf:a aac_adtstoasc";
        private const long DefaultSeekTicks = 630_630_000L;
        private const string DefaultFfmpegVersion = "5.0";

        private static IMediaEncoder CreateEncoder(string ffmpegVersion = DefaultFfmpegVersion, params string[] encoders)
        {
            var mediaEncoder = new Mock<IMediaEncoder>();
            mediaEncoder
                .SetupGet(e => e.EncoderVersion)
                .Returns(Version.Parse(ffmpegVersion));
            mediaEncoder
                .Setup(e => e.SupportsEncoder(It.IsAny<string>()))
                .Returns((string name) => Array.IndexOf(encoders, name) >= 0);
            return mediaEncoder.Object;
        }

        private static EncodingJobInfo CreateState(
            TranscodingJobType jobType,
            string outputVideoCodec,
            string outputAudioCodec,
            string audioStreamCodec,
            string inputContainer,
            long startTimeTicks)
        {
            return new EncodingJobInfo(jobType)
            {
                IsVideoRequest = true,
                OutputVideoCodec = outputVideoCodec,
                OutputAudioCodec = outputAudioCodec,
                InputContainer = inputContainer,
                RunTimeTicks = TimeSpan.FromMinutes(10).Ticks,
                AudioStream = new MediaStream
                {
                    Type = MediaStreamType.Audio,
                    Codec = audioStreamCodec
                },
                BaseRequest = new BaseEncodingJobOptions
                {
                    StartTimeTicks = startTimeTicks
                }
            };
        }

        private static EncodingJobInfo CreateAudioState(TranscodingJobType jobType, string outputAudioCodec, int sourceChannels)
            => new EncodingJobInfo(jobType)
            {
                OutputAudioCodec = outputAudioCodec,
                AudioStream = new MediaStream { Type = MediaStreamType.Audio, Codec = "ac3", Channels = sourceChannels },
                BaseRequest = new BaseEncodingJobOptions()
            };

        [Theory]
        [InlineData(TranscodingJobType.Hls, "libx264", "copy", "aac", "ts", DefaultSeekTicks, DefaultFfmpegVersion, "mp4", "ts", BothFilters)]
        [InlineData(TranscodingJobType.Hls, "libx264", "copy", "aac", "ts", DefaultSeekTicks, DefaultFfmpegVersion, "mp4", "aac", BothFilters)]
        [InlineData(TranscodingJobType.Hls, "libx264", "copy", "aac", "ts", DefaultSeekTicks, DefaultFfmpegVersion, "mp4", "hls", BothFilters)]
        [InlineData(TranscodingJobType.Progressive, "libx264", "copy", "aac", "ts", DefaultSeekTicks, DefaultFfmpegVersion, "mp4", "ts", AdtsOnly)]
        [InlineData(TranscodingJobType.Hls, "copy", "copy", "aac", "ts", DefaultSeekTicks, DefaultFfmpegVersion, "mp4", "ts", AdtsOnly)]
        [InlineData(TranscodingJobType.Hls, "libx264", "aac", "aac", "ts", DefaultSeekTicks, DefaultFfmpegVersion, "mp4", "ts", AdtsOnly)]
        [InlineData(TranscodingJobType.Hls, "libx264", "copy", "aac", "wtv", DefaultSeekTicks, DefaultFfmpegVersion, "mp4", "ts", AdtsOnly)]
        [InlineData(TranscodingJobType.Hls, "libx264", "copy", "aac", "ts", 0L, DefaultFfmpegVersion, "mp4", "ts", AdtsOnly)]
        [InlineData(TranscodingJobType.Hls, "libx264", "copy", "aac", "ts", DefaultSeekTicks, "4.4.6", "mp4", "ts", AdtsOnly)]
        [InlineData(TranscodingJobType.Hls, "libx264", "copy", "aac", "ts", DefaultSeekTicks, DefaultFfmpegVersion, "ts", "ts", NoiseOnly)]
        [InlineData(TranscodingJobType.Hls, "libx264", "copy", "aac", "ts", DefaultSeekTicks, DefaultFfmpegVersion, "mp4", "mkv", NoiseOnly)]
        [InlineData(TranscodingJobType.Hls, "libx264", "copy", "ac3", "ts", DefaultSeekTicks, DefaultFfmpegVersion, "mp4", "ts", NoiseOnly)]
        public void BitStreamFilters_AppliesGates(
            TranscodingJobType jobType,
            string outputVideoCodec,
            string outputAudioCodec,
            string audioStreamCodec,
            string inputContainer,
            long startTicks,
            string ffmpegVersion,
            string segmentContainer,
            string mediaSourceContainer,
            string expected)
        {
            var state = CreateState(jobType, outputVideoCodec, outputAudioCodec, audioStreamCodec, inputContainer, startTicks);
            var result = AudioEncodingArguments.GetBitStreamFilters(state, segmentContainer, mediaSourceContainer, CreateEncoder(ffmpegVersion));
            Assert.Equal(expected, result);
        }

        [Theory]
        [InlineData("aac", new[] { "aac_at", "libfdk_aac" }, "aac_at")]
        [InlineData("aac", new[] { "libfdk_aac" }, "libfdk_aac")]
        [InlineData("aac", new string[0], "aac")]
        [InlineData("not a codec!", new string[0], "aac")]
        [InlineData("dts", new string[0], "dca")]
        [InlineData("mp3", new string[0], "libmp3lame")]
        [InlineData("AC3", new string[0], "ac3")]
        public void SelectEncoder_PrefersTheBestEncoderTheBuildOffers(string outputCodec, string[] encoders, string expected)
        {
            var state = CreateAudioState(TranscodingJobType.Hls, outputCodec, 2);

            Assert.Equal(expected, AudioEncodingArguments.SelectEncoder(state, CreateEncoder(DefaultFfmpegVersion, encoders)));
        }

        [Theory]
        [InlineData(TranscodingJobType.Hls, "mp3", 6, 2)] // libmp3lame is limited to stereo
        [InlineData(TranscodingJobType.Hls, "aac", 5, 6)] // HLS gets an LFE channel added
        [InlineData(TranscodingJobType.Hls, "aac", 7, 8)]
        [InlineData(TranscodingJobType.Hls, "aac", 3, 2)] // other layouts downmix to stereo
        [InlineData(TranscodingJobType.Progressive, "aac", 5, 5)]
        [InlineData(TranscodingJobType.Hls, "copy", 5, 5)] // a copied stream keeps its layout
        public void GetChannels_HonoursEncoderLimitsAndHlsLayouts(TranscodingJobType jobType, string outputCodec, int sourceChannels, int expected)
        {
            var state = CreateAudioState(jobType, outputCodec, sourceChannels);

            Assert.Equal(expected, AudioEncodingArguments.GetChannels(state, state.AudioStream, outputCodec, CreateEncoder()));
        }

        [Fact]
        public void GetChannels_CapsAtTheTranscodingMaximum()
        {
            var state = CreateAudioState(TranscodingJobType.Hls, "aac", 6);
            state.BaseRequest.TranscodingMaxAudioChannels = 2;

            Assert.Equal(2, AudioEncodingArguments.GetChannels(state, state.AudioStream, "aac", CreateEncoder()));
        }

        [Theory]
        [InlineData(null, "aac", 6, 6, 640000)]
        [InlineData(96000, "aac", 6, 6, 96000)]
        [InlineData(null, "aac", 2, 2, 256000)]
        [InlineData(null, "dts", 6, 6, 768000)]
        [InlineData(null, "flac", 2, 2, 256000)]
        public void GetBitrate_UsesCodecDefaultsUnderTheRequestedCeiling(int? requested, string codec, int sourceChannels, int outputChannels, int expected)
        {
            var stream = new MediaStream { Type = MediaStreamType.Audio, Channels = sourceChannels };

            Assert.Equal(expected, AudioEncodingArguments.GetBitrate(requested, codec, stream, outputChannels));
        }

        [Theory]
        [InlineData(true, true, "libfdk_aac", "aac", 256000, " -vbr:a 5")]
        [InlineData(false, true, "libfdk_aac", "aac", 256000, " -ab 256000")]
        [InlineData(true, false, "libfdk_aac", "aac", 256000, " -ab 256000")]
        [InlineData(true, true, "aac", "aac", 256000, " -ab 256000")] // the native encoder has no VBR mode here
        [InlineData(true, true, "flac", "flac", 256000, "")]
        [InlineData(true, true, "libfdk_aac", "aac", null, "")]
        public void GetRateControl_PicksVbrConstantOrNothing(bool optionsVbr, bool requestVbr, string encoder, string codec, int? bitrate, string expected)
        {
            var state = CreateAudioState(TranscodingJobType.Hls, codec, 2);
            state.OutputAudioBitrate = bitrate;
            state.OutputAudioChannels = 2;
            state.BaseRequest.EnableAudioVbrEncoding = requestVbr;
            var options = new EncodingOptions { EnableAudioVbr = optionsVbr };

            Assert.Equal(expected, AudioEncodingArguments.GetRateControl(state, options, encoder, codec));
        }

        [Fact]
        public void GetFilters_BoostsAStereoDownmix()
        {
            var state = CreateAudioState(TranscodingJobType.Hls, "aac", 6);
            state.OutputAudioChannels = 2;
            var options = new EncodingOptions { DownMixAudioBoost = 2 };

            Assert.Equal(" -af \"volume=2\"", AudioEncodingArguments.GetFilters(state, options));
        }

        [Fact]
        public void GetFilters_IsEmptyWithoutADownmix()
        {
            var state = CreateAudioState(TranscodingJobType.Hls, "aac", 2);
            state.OutputAudioChannels = 2;

            Assert.Equal(string.Empty, AudioEncodingArguments.GetFilters(state, new EncodingOptions()));
        }

        [Theory]
        [InlineData("webm", "opus")]
        [InlineData("MKV", "aac")]
        [InlineData("ts", "mp3")]
        [InlineData("", "aac")]
        [InlineData("wav", "wav")]
        public void InferCodec_MapsContainers(string container, string expected)
            => Assert.Equal(expected, AudioEncodingArguments.InferCodec(container));
    }
}
