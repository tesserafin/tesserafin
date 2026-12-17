using Tesserafin.Model.Entities;

namespace Tesserafin.Controller.MediaEncoding;

/// <summary>Renders bitstream filters for copied video in HLS and progressive MPEG-TS.</summary>
internal static class VideoBitStreamArguments
{
    internal static string GetFilters(MediaStream video, DynamicHdrMetadataRemoval removal)
    {
        if (video.NalLengthSize == "0")
        {
            return string.Empty;
        }

        if (EncodingHelper.IsH264(video))
        {
            return " -bsf:v h264_mp4toannexb";
        }

        var hevc = EncodingHelper.IsH265(video);
        if (!hevc && !EncodingHelper.IsAv1(video))
        {
            return string.Empty;
        }

        var metadata = removal.Filter switch
        {
            BitStreamFilterOptionType.HevcMetadataRemoveDovi => "hevc_metadata=remove_dovi=1",
            BitStreamFilterOptionType.HevcMetadataRemoveHdr10Plus => "hevc_metadata=remove_hdr10plus=1",
            BitStreamFilterOptionType.Av1MetadataRemoveDovi => "av1_metadata=remove_dovi=1",
            BitStreamFilterOptionType.Av1MetadataRemoveHdr10Plus => "av1_metadata=remove_hdr10plus=1",
            BitStreamFilterOptionType.DoviRpuStrip => "dovi_rpu=strip=1",
            _ => string.Empty,
        };

        if (hevc)
        {
            return " -bsf:v hevc_mp4toannexb" + (metadata.Length == 0 ? string.Empty : "," + metadata);
        }

        return metadata.Length == 0 ? string.Empty : " -bsf:v " + metadata;
    }
}
