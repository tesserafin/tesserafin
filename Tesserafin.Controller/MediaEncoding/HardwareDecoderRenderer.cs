using System;
using System.Text;

namespace Tesserafin.Controller.MediaEncoding;

/// <summary>Formats the input decoder options in FFmpeg argument order.</summary>
internal static class HardwareDecoderRenderer
{
    internal static string Render(HardwareDecoderPlan plan)
    {
        if (plan.IsSoftware)
        {
            return string.Empty;
        }

        var (accelerator, format) = plan.Backend switch
        {
            DecoderBackend.Vaapi => ("vaapi", "vaapi"),
            DecoderBackend.D3d11 => ("d3d11va", "d3d11"),
            DecoderBackend.Qsv => ("qsv", "qsv"),
            DecoderBackend.Cuda => ("cuda", "cuda"),
            DecoderBackend.VideoToolbox => ("videotoolbox", "videotoolbox_vld"),
            DecoderBackend.Rkmpp => ("rkmpp", "drm_prime"),
            _ => throw new ArgumentOutOfRangeException(nameof(plan))
        };
        var args = new StringBuilder(" -hwaccel ").Append(accelerator);
        if (plan.HardwareSurface)
        {
            args.Append(" -hwaccel_output_format ").Append(format);
        }

        if (plan.HardwareSurface || plan.Backend == DecoderBackend.VideoToolbox)
        {
            args.Append(" -noautorotate");
            if (plan.ResetRotation)
            {
                args.Append(" -display_rotation 0");
            }
        }

        if (plan.AllowProfileMismatch)
        {
            args.Append(" -hwaccel_flags +allow_profile_mismatch");
        }

        if (plan.UnsafeOutput)
        {
            args.Append(" -hwaccel_flags +unsafe_output");
        }

        if (plan.Backend == DecoderBackend.D3d11)
        {
            args.Append(" -threads 2");
        }
        else if (plan.EnhancedNvdec)
        {
            args.Append(" -threads 1");
        }

        if (plan.DecoderName is not null)
        {
            args.Append(" -c:v ").Append(plan.DecoderName);
        }

        if (plan.Afbc)
        {
            args.Append(" -afbc rga");
        }

        return args.ToString();
    }
}
