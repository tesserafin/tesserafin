#nullable disable

using System;
using Tesserafin.Data.Enums;
using Tesserafin.Extensions;

namespace Tesserafin.Controller.MediaEncoding;

/// <summary>Which dynamic HDR metadata a stream copy must strip for the client.</summary>
internal enum DynamicHdrMetadataRemovalPlan
{
    None,
    RemoveDovi,
    RemoveHdr10Plus,
}

/// <summary>
/// Decides which dynamic HDR metadata (Dolby Vision RPU, HDR10+) a stream copy has to remove,
/// and whether the FFmpeg build has a bitstream filter that can remove it.
/// </summary>
internal readonly record struct DynamicHdrMetadataRemoval(BitStreamFilterOptionType? Filter, bool Supported)
{
    internal bool RemovesDovi => Supported && Filter is BitStreamFilterOptionType.HevcMetadataRemoveDovi
        or BitStreamFilterOptionType.Av1MetadataRemoveDovi or BitStreamFilterOptionType.DoviRpuStrip;

    internal static DynamicHdrMetadataRemoval Resolve(EncodingJobInfo state, IMediaEncoder encoder)
    {
        var plan = Plan(state);
        if (plan == DynamicHdrMetadataRemovalPlan.None)
        {
            return new(null, true);
        }

        var hevc = EncodingHelper.IsH265(state.VideoStream);
        var av1 = EncodingHelper.IsAv1(state.VideoStream);
        if (plan == DynamicHdrMetadataRemovalPlan.RemoveDovi)
        {
            var native = hevc ? BitStreamFilterOptionType.HevcMetadataRemoveDovi : BitStreamFilterOptionType.Av1MetadataRemoveDovi;
            if ((hevc || av1) && encoder.SupportsBitStreamFilterWithOption(native))
            {
                return new(native, true);
            }

            return new(BitStreamFilterOptionType.DoviRpuStrip, encoder.SupportsBitStreamFilterWithOption(BitStreamFilterOptionType.DoviRpuStrip));
        }

        var filter = hevc ? BitStreamFilterOptionType.HevcMetadataRemoveHdr10Plus : BitStreamFilterOptionType.Av1MetadataRemoveHdr10Plus;
        return new(filter, (hevc || av1) && encoder.SupportsBitStreamFilterWithOption(filter));
    }

    /// <summary>
    /// Check if dynamic HDR metadata should be removed during stream copy.
    /// Please note this check assumes the range check has already been done
    /// and trivial fallbacks like HDR10+ to HDR10, DOVIWithHDR10 to HDR10 is already checked.
    /// </summary>
    /// <param name="state">The encoding job, whose video stream is HDR.</param>
    /// <returns>The metadata to remove.</returns>
    private static DynamicHdrMetadataRemovalPlan Plan(EncodingJobInfo state)
    {
        var videoStream = state.VideoStream;
        if (videoStream.VideoRange is not VideoRange.HDR)
        {
            return DynamicHdrMetadataRemovalPlan.None;
        }

        var requestedRangeTypes = state.GetRequestedRangeTypes(state.VideoStream.Codec);
        if (requestedRangeTypes.Length == 0)
        {
            return DynamicHdrMetadataRemovalPlan.None;
        }

        var requestHasHDR10 = requestedRangeTypes.Contains(VideoRangeType.HDR10.ToString(), StringComparison.OrdinalIgnoreCase);
        var requestHasDOVI = requestedRangeTypes.Contains(VideoRangeType.DOVI.ToString(), StringComparison.OrdinalIgnoreCase);
        var requestHasDOVIwithEL = requestedRangeTypes.Contains(VideoRangeType.DOVIWithEL.ToString(), StringComparison.OrdinalIgnoreCase);
        var requestHasDOVIwithELHDR10plus = requestedRangeTypes.Contains(VideoRangeType.DOVIWithELHDR10Plus.ToString(), StringComparison.OrdinalIgnoreCase);

        var shouldRemoveHdr10Plus = false;
        // Case 1: Client supports HDR10, does not support DOVI with EL but EL presets
        var shouldRemoveDovi = (!requestHasDOVIwithEL && requestHasHDR10) && videoStream.VideoRangeType == VideoRangeType.DOVIWithEL;

        // Case 2: Client supports DOVI, does not support broken DOVI config
        // Client does not report DOVI support should be allowed to copy bad data for remuxing as HDR10 players would not crash
        shouldRemoveDovi = shouldRemoveDovi || (requestHasDOVI && videoStream.VideoRangeType == VideoRangeType.DOVIInvalid);

        // Special case: we have a video with both EL and HDR10+
        // If the client supports EL but not in the case of coexistence with HDR10+, remove HDR10+ for compatibility reasons.
        // Otherwise, remove DOVI if the client is not a DOVI player
        if (videoStream.VideoRangeType == VideoRangeType.DOVIWithELHDR10Plus)
        {
            shouldRemoveHdr10Plus = requestHasDOVIwithEL && !requestHasDOVIwithELHDR10plus;
            shouldRemoveDovi = shouldRemoveDovi || !shouldRemoveHdr10Plus;
        }

        if (shouldRemoveDovi)
        {
            return DynamicHdrMetadataRemovalPlan.RemoveDovi;
        }

        // If the client is a Dolby Vision Player, remove the HDR10+ metadata to avoid playback issues
        shouldRemoveHdr10Plus = shouldRemoveHdr10Plus || (requestHasDOVI && videoStream.VideoRangeType == VideoRangeType.DOVIWithHDR10Plus);
        return shouldRemoveHdr10Plus ? DynamicHdrMetadataRemovalPlan.RemoveHdr10Plus : DynamicHdrMetadataRemovalPlan.None;
    }
}
