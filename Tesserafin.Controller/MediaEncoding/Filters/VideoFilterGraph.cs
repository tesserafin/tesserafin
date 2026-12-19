using System;
using System.Collections.Immutable;

namespace Tesserafin.Controller.MediaEncoding.Filters;

/// <summary>Connects the rendered chains to the selected input streams.</summary>
internal static class VideoFilterGraph
{
    internal static string ColorProperties(string? transfer, bool toneMap)
    {
        if (!toneMap)
        {
            return "setparams=color_primaries=bt709:color_trc=bt709:colorspace=bt709";
        }

        var trc = string.Equals(transfer, "arib-std-b67", StringComparison.OrdinalIgnoreCase) ? "arib-std-b67" : "smpte2084";
        return $"setparams=color_primaries=bt2020:color_trc={trc}:colorspace=bt2020nc";
    }

    internal static string Render(
        (ImmutableArray<string> MainFilters, ImmutableArray<string> SubFilters, ImmutableArray<string> OverlayFilters) chains,
        double? frameRate,
        bool deinterlace,
        int? videoIndex,
        int? subtitleIndex,
        bool external)
    {
        var main = Join(chains.MainFilters);
        if (frameRate.HasValue)
        {
            // Deinterlacing needs the original timing before the output cadence is applied.
            var fps = FormattableString.Invariant($"fps={frameRate}");
            main = main.Length == 0 ? fps : deinterlace ? main + "," + fps : fps + "," + main;
        }

        var overlay = Join(chains.OverlayFilters);
        if (overlay.Length == 0)
        {
            return main.Length == 0 ? string.Empty : $" -vf \"{main}\"";
        }

        var subtitles = Join(chains.SubFilters);
        if (!videoIndex.HasValue || subtitles.Length == 0)
        {
            return string.Empty;
        }

        // Text overlays generate their own alpha source. Bitmap overlays consume an input pad.
        var pad = subtitleIndex.HasValue ? FormattableString.Invariant($"[{(external ? 1 : 0)}:{subtitleIndex}]") : string.Empty;
        var video = FormattableString.Invariant($"[0:{videoIndex}]");
        if (main.Length > 0)
        {
            video += main + "[main];[main]";
        }

        return $" -filter_complex \"{pad}{subtitles}[sub];{video}[sub]{overlay}\"";
    }

    private static string Join(ImmutableArray<string> filters)
        => string.Join(',', filters.RemoveAll(string.IsNullOrEmpty));
}
