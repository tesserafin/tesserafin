using System;
using System.Collections.Generic;

namespace Tesserafin.Playback.Decision;

/// <summary>
/// Whether one text subtitle format can be converted into another: any can, except <c>ass</c> and
/// <c>ssa</c>, which convert neither from nor to another format. Same rule as
/// <c>MediaStream.SupportsSubtitleConversionTo</c>.
/// </summary>
public static class SubtitleTextConversion
{
    private static readonly IReadOnlySet<string> NoConversion =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "ass", "ssa" };

    /// <summary>
    /// Whether a text subtitle in <paramref name="fromFormat"/> can be converted to <paramref name="toFormat"/>.
    /// </summary>
    /// <param name="fromFormat">The source text subtitle format.</param>
    /// <param name="toFormat">The candidate target text subtitle format.</param>
    /// <returns><see langword="true"/> unless either format is <c>ass</c> or <c>ssa</c>.</returns>
    public static bool CanConvert(string fromFormat, string toFormat) =>
        !NoConversion.Contains(fromFormat) && !NoConversion.Contains(toFormat);
}
