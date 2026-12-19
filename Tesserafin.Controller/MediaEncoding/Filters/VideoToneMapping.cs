using System;
using Tesserafin.Model.Entities;

namespace Tesserafin.Controller.MediaEncoding.Filters;

/// <summary>Color conversion parameters captured before rendering the selected HDR filter.</summary>
internal readonly record struct VideoToneMapping(
    TonemappingAlgorithm Algorithm,
    TonemappingMode Mode,
    TonemappingRange Range,
    double Peak,
    double Desat,
    double Parameter)
{
    private string RangeOption => Range is TonemappingRange.tv or TonemappingRange.pc ? ":range=" + Range : string.Empty;

    internal static TonemappingMode SupportedMode(TonemappingMode mode, Version? version) => mode switch
    {
        TonemappingMode.max or TonemappingMode.rgb when version >= new Version(5, 1, 3) => mode,
        TonemappingMode.lum or TonemappingMode.itp when version >= new Version(7, 0, 1) => mode,
        _ => TonemappingMode.auto
    };

    internal string Render(string filter, string format)
    {
        var result = FormattableString.Invariant($"{filter}=format={format}:p=bt709:t=bt709:m=bt709:tonemap={Algorithm}:peak={Peak}:desat={Desat}");
        if (Mode != TonemappingMode.auto)
        {
            result += ":tonemap_mode=" + Mode;
        }

        if (Parameter != 0)
        {
            result += FormattableString.Invariant($":param={Parameter}");
        }

        return result + RangeOption;
    }

    internal string Libplacebo(VideoGeometry geometry, bool tonemap)
    {
        const string filter = "libplacebo=upscaler=none:downscaler=none";
        var size = geometry.Resizes ? FormattableString.Invariant($":w={geometry.Width}:h={geometry.Height}") : string.Empty;
        var result = filter + size + ":format=bgra";
        if (!tonemap)
        {
            return result;
        }

        var algorithm = Algorithm switch
        {
            TonemappingAlgorithm.bt2390 => "bt.2390",
            TonemappingAlgorithm.none => "clip",
            _ => Algorithm.ToString()
        };
        return result + ":tonemapping=" + algorithm + ":peak_detect=0:color_primaries=bt709:color_trc=bt709:colorspace=bt709" + RangeOption;
    }
}
