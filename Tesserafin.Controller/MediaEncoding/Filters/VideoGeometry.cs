using System;
using System.Globalization;

namespace Tesserafin.Controller.MediaEncoding.Filters;

/// <summary>Source dimensions and even output dimensions in the orientation used by the filter.</summary>
internal readonly record struct VideoGeometry(int? SourceWidth, int? SourceHeight, int? Width, int? Height)
{
    internal bool Resizes => Width.HasValue && Height.HasValue && (Width != SourceWidth || Height != SourceHeight);

    internal static string Transpose(int? rotation) => rotation switch
    {
        90 => "cclock",
        -90 => "clock",
        180 or -180 => "reversal",
        _ => string.Empty
    };

    internal static VideoGeometry Resolve(int? sourceWidth, int? sourceHeight, int? width, int? height, int? maxWidth, int? maxHeight)
    {
        var w = width ?? sourceWidth;
        var h = height ?? sourceHeight;
        if (w is not > 0 || h is not > 0)
        {
            return default;
        }

        var limitW = Math.Min(maxWidth ?? w.Value, 4096);
        var limitH = Math.Min(maxHeight ?? h.Value, 4096);
        if (limitW < 2 || limitH < 2)
        {
            return default;
        }

        var scale = Math.Min(1, Math.Min((double)limitW / w.Value, (double)limitH / h.Value));
        var outputWidth = Math.Min(limitW, Convert.ToInt32(w.Value * scale)) & ~1;
        var outputHeight = Math.Min(limitH, Convert.ToInt32(h.Value * scale)) & ~1;
        return outputWidth > 0 && outputHeight > 0
            ? new VideoGeometry(sourceWidth, sourceHeight, outputWidth, outputHeight)
            : default;
    }

    internal bool SupportsRatio(int limit)
        => limit >= 1 && SourceWidth is > 0 && SourceHeight is > 0
            && Width * (long)limit >= SourceWidth && Width <= SourceWidth * (long)limit
            && Height * (long)limit >= SourceHeight && Height <= SourceHeight * (long)limit;

    internal string Scale(string filter, string format, bool swap = false)
    {
        var size = Resizes
            ? FormattableString.Invariant($"w={(swap ? Height : Width)}:h={(swap ? Width : Height)}")
            : string.Empty;
        if (!string.IsNullOrEmpty(format))
        {
            size += (Resizes ? ":" : string.Empty) + "format=" + format;
        }

        return size.Length == 0 ? string.Empty : filter + "=" + size;
    }

    internal string GraphicalSubtitle(int? subtitleWidth, int? subtitleHeight)
    {
        if (Width is not > 0 || Height is not > 0)
        {
            return string.Empty;
        }

        var sameAspect = subtitleWidth is > 0 && subtitleHeight is > 0
            && Math.Abs(((double)Width.Value / Height.Value) - ((double)subtitleWidth.Value / subtitleHeight.Value)) < 0.01f;
        const string padded = @"scale,scale=-1:{1}:fast_bilinear,crop,pad=max({0}\,iw):max({1}\,ih):(ow-iw)/2:(oh-ih)/2:black@0,crop={0}:{1}";
        return string.Format(CultureInfo.InvariantCulture, sameAspect ? "scale,scale={0}:{1}:fast_bilinear" : padded, Width, Height);
    }

    internal string AlphaSource(long? startTicks, float? frameRate)
    {
        if (!Width.HasValue || !Height.HasValue)
        {
            return string.Empty;
        }

        var start = startTicks is > 0
            ? TimeSpan.FromTicks(startTicks.Value).ToString(@"hh\\\:mm\\\:ss\\\.fff", CultureInfo.InvariantCulture)
            : "0";
        return FormattableString.Invariant($"alphasrc=s={Width}x{Height}:r={frameRate ?? 25}:start='{start}'");
    }
}
