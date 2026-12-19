namespace Tesserafin.Controller.MediaEncoding;

/// <summary>The encoder, decoder and device chosen together for one FFmpeg command.</summary>
public sealed class VideoInputPlan
{
    internal VideoInputPlan(string encoder, HardwareDecoderPlan decoder = default, HardwareDevicePlan? device = null)
    {
        Encoder = encoder;
        Decoder = decoder;
        Device = device;
    }

    /// <summary>Gets the selected FFmpeg video encoder or stream copy.</summary>
    public string Encoder { get; }

    internal HardwareDecoderPlan Decoder { get; }

    internal HardwareDevicePlan? Device { get; }

    internal FfmpegArguments HardwareArguments => Device is null ? FfmpegArguments.Empty : HardwareDeviceRenderer.Render(Device, Decoder);
}
