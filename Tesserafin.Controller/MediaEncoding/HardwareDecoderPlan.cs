namespace Tesserafin.Controller.MediaEncoding;

/// <summary>Resolved input options. The default value leaves decoding to FFmpeg.</summary>
internal readonly record struct HardwareDecoderPlan(
    DecoderBackend Backend,
    bool HardwareSurface,
    bool ResetRotation,
    bool AllowProfileMismatch,
    bool EnhancedNvdec,
    bool UnsafeOutput,
    bool Afbc,
    string? DecoderName)
{
    internal bool IsSoftware => Backend == DecoderBackend.Software;
}
