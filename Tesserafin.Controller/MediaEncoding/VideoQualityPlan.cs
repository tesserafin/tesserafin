using System.Globalization;

namespace Tesserafin.Controller.MediaEncoding;

/// <summary>Device and job decisions captured before formatting the video arguments.</summary>
internal readonly record struct VideoQualityPlan(
    VideoRateControlPlan RateControl,
    bool LowPower,
    bool LimitAsyncDepth,
    double? FrameRate,
    string Profile,
    string? Level,
    bool SvtAv1Parameters,
    bool DisableA53Captions)
{
    internal static string? NormalizeLevel(string? codec, string? level)
    {
        if (!double.TryParse(level, CultureInfo.InvariantCulture, out var value) || !double.IsFinite(value))
        {
            return null;
        }

        // Compatibility ceilings in codec units: AV1 5.3, HEVC 5.0 and AVC 5.1.
        return codec?.ToUpperInvariant() switch
        {
            "AV1" when value is < 0 or >= 15 => "15",
            "HEVC" or "H265" when value is < 0 or >= 150 => "150",
            "H264" when value is < 0 or >= 51 => "51",
            _ => level
        };
    }
}
