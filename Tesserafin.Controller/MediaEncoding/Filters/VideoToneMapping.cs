using System;

namespace Tesserafin.Controller.MediaEncoding.Filters;

/// <summary>HDR to SDR with the BT.2390 curve, the same on every device.</summary>
internal static class VideoToneMapping
{
    /// <summary>The video processor of Intel gives a dark picture, hence the brightness.</summary>
    internal const string IntelVaapi = "procamp_vaapi=b=16,tonemap_vaapi=format=nv12:p=bt709:t=bt709:m=bt709:extra_hw_frames=32";

    internal static string Software(string format)
        => "tonemapx=tonemap=bt2390:desat=0:peak=100:t=bt709:m=bt709:p=bt709:format=" + format;

    internal static string Render(string filter, string format, bool fullRange)
        => filter + "=format=" + format + ":p=bt709:t=bt709:m=bt709:tonemap=bt2390:peak=100:desat=0" + Range(fullRange);

    internal static string Libplacebo(VideoGeometry geometry, bool tonemap, bool fullRange)
    {
        const string Filter = "libplacebo=upscaler=none:downscaler=none";
        var size = geometry.Resizes ? FormattableString.Invariant($":w={geometry.Width}:h={geometry.Height}") : string.Empty;
        var result = Filter + size + ":format=bgra";
        return tonemap
            ? result + ":tonemapping=bt.2390:peak_detect=0:color_primaries=bt709:color_trc=bt709:colorspace=bt709" + Range(fullRange)
            : result;
    }

    private static string Range(bool full) => full ? ":range=pc" : string.Empty;
}
