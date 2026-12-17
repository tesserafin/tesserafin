using System;

namespace Tesserafin.Controller.MediaEncoding.Filters;

/// <summary>Valid picture adjustments shared by VA-API and QSV video processing.</summary>
internal readonly record struct VideoProcAmp(double? Brightness, double? Contrast)
{
    internal static VideoProcAmp Resolve(double brightness, double contrast)
        => new(brightness is >= -100 and <= 100 and not 0 ? brightness : null, contrast is > 1 and <= 10 ? contrast : null);

    internal string VaapiToneMap()
    {
        const string toneMap = "tonemap_vaapi=format=nv12:p=bt709:t=bt709:m=bt709:extra_hw_frames=32";
        var settings = Brightness.HasValue ? FormattableString.Invariant($"b={Brightness}") : string.Empty;
        if (Contrast.HasValue)
        {
            settings += (Brightness.HasValue ? ":" : string.Empty) + FormattableString.Invariant($"c={Contrast}");
        }

        return settings.Length == 0 ? toneMap : "procamp_vaapi=" + settings + "," + toneMap;
    }
}
