namespace Tesserafin.Controller.MediaEncoding;

/// <summary>The selected input accelerator, independent of the output encoder.</summary>
internal enum DecoderBackend
{
    Software,
    Vaapi,
    D3d11,
    Qsv,
    Cuda,
    VideoToolbox,
    Rkmpp
}
