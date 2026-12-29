using System;
using System.Collections.Immutable;
using Tesserafin.Model.Configuration;
using Tesserafin.Model.Entities;

namespace Tesserafin.Controller.MediaEncoding;

/// <summary>
/// What the graphics card of this server was seen to do, one trial at a time. The default value
/// stands for a card that has proven nothing: everything beyond H.264 output is left to the processor.
/// </summary>
public readonly record struct HardwareVideoSupport
{
    /// <summary>
    /// Every input, output and tone mapper. The trials assume it in order to build the commands
    /// that then prove or disprove it.
    /// </summary>
    public static readonly HardwareVideoSupport Everything = new()
    {
        AnyInput = true,
        Outputs = ImmutableHashSet.Create(StringComparer.OrdinalIgnoreCase, "hevc", "av1"),
        ToneMapping = new ToneMappingSupport(true, true, true, true)
    };

    /// <summary>
    /// Gets the inputs that decode, as given by <see cref="Input"/>.
    /// </summary>
    public ImmutableHashSet<string>? Inputs { get; init; }

    /// <summary>
    /// Gets the video codecs that encode, besides H.264.
    /// </summary>
    public ImmutableHashSet<string>? Outputs { get; init; }

    /// <summary>
    /// Gets the ways of converting HDR to SDR that work.
    /// </summary>
    public ToneMappingSupport ToneMapping { get; init; }

    private bool AnyInput { get; init; }

    /// <summary>
    /// Names a decoder input: the codec is not enough, a card may decode 8 bits and not 10.
    /// </summary>
    /// <param name="codec">The canonical codec name.</param>
    /// <param name="pixelFormat">The pixel format of the stream.</param>
    /// <returns>The name of the input.</returns>
    public static string Input(string codec, string? pixelFormat)
        => codec + "/" + (string.Equals(pixelFormat, "yuvj420p", StringComparison.OrdinalIgnoreCase) ? "yuv420p" : pixelFormat);

    /// <summary>
    /// Tells whether the card decodes a stream.
    /// </summary>
    /// <param name="codec">The canonical codec name.</param>
    /// <param name="pixelFormat">The pixel format of the stream.</param>
    /// <returns><c>true</c> if it was seen to.</returns>
    public bool CanDecode(string codec, string? pixelFormat)
    {
        // FFmpeg cannot encode VC-1, so there is no sample of it. The cards that dropped it dropped
        // MPEG-2 as well; one that did not is caught by the software retry of the failed job.
        var input = Input(string.Equals(codec, "vc1", StringComparison.OrdinalIgnoreCase) ? "mpeg2video" : codec, pixelFormat);
        return AnyInput || Inputs?.Contains(input) == true;
    }

    /// <summary>
    /// Tells whether the card encodes to a codec. H.264 is what its selection was verified with.
    /// </summary>
    /// <param name="codec">The canonical codec name.</param>
    /// <returns><c>true</c> if it was seen to.</returns>
    public bool CanEncode(string codec)
        => codec.ToUpperInvariant() is not ("HEVC" or "AV1") || Outputs?.Contains(codec) == true;

    /// <summary>
    /// Tells whether an encode to a codec goes through the card: it is switched on, FFmpeg has its
    /// encoder, and it was seen to work.
    /// </summary>
    /// <param name="codec">The canonical codec name.</param>
    /// <param name="options">The encoding options.</param>
    /// <param name="mediaEncoder">The media encoder.</param>
    /// <returns><c>true</c> if the card does it.</returns>
    public bool EncodesOnCard(string codec, EncodingOptions options, IMediaEncoder mediaEncoder)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(mediaEncoder);

        return options.EnableHardwareEncoding
            && options.HardwareAccelerationType != HardwareAccelerationType.none
            && CanEncode(codec)
            && mediaEncoder.SupportsEncoder(codec + "_" + options.HardwareAccelerationType);
    }

    /// <summary>
    /// Adds what another trial has proven.
    /// </summary>
    /// <param name="other">The result to add.</param>
    /// <returns>Both results together.</returns>
    public HardwareVideoSupport With(HardwareVideoSupport other) => new()
    {
        AnyInput = AnyInput || other.AnyInput,
        Inputs = Union(Inputs, other.Inputs),
        Outputs = Union(Outputs, other.Outputs),
        ToneMapping = new ToneMappingSupport(
            ToneMapping.Gpu || other.ToneMapping.Gpu,
            ToneMapping.Vulkan || other.ToneMapping.Vulkan,
            ToneMapping.IntelVpp || other.ToneMapping.IntelVpp,
            ToneMapping.NativeVideoToolbox || other.ToneMapping.NativeVideoToolbox)
    };

    private static ImmutableHashSet<string> Union(ImmutableHashSet<string>? first, ImmutableHashSet<string>? second)
        => (first ?? ImmutableHashSet.Create<string>(StringComparer.OrdinalIgnoreCase)).Union(second ?? []);
}
