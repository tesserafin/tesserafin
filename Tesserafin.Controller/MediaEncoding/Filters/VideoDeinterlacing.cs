namespace Tesserafin.Controller.MediaEncoding.Filters;

/// <summary>Deinterlacing rate and method after checking the decoder surface and filter support.</summary>
internal readonly record struct VideoDeinterlacing(bool DoubleRate, bool UseBwdif)
{
    internal static bool UseDoubleRate(bool enabled, double? frameRate) => enabled && frameRate <= 30;

    internal string Vaapi() => DoubleRate ? "deinterlace_vaapi=rate=field" : "deinterlace_vaapi=rate=frame";

    internal static string Qsv() => "deinterlace_qsv=mode=2";

    internal string OpenCl() => Render("opencl");

    internal string VideoToolbox() => Render("videotoolbox");

    private string Render(string suffix) => (UseBwdif ? "bwdif_" : "yadif_") + suffix + (DoubleRate ? "=1:-1:0" : "=0:-1:0");
}
