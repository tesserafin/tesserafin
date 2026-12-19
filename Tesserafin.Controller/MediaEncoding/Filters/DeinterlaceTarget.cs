namespace Tesserafin.Controller.MediaEncoding.Filters;

/// <summary>Filter surface chosen by the pipeline for deinterlacing.</summary>
internal enum DeinterlaceTarget
{
    Software,
    Cuda,
    Vaapi,
    Qsv,
    OpenCl,
    VideoToolbox
}
