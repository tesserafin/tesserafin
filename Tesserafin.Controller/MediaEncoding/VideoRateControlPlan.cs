using Tesserafin.Model.Entities;

namespace Tesserafin.Controller.MediaEncoding;

/// <summary>Resolved inputs for the preset and rate control portion of a video command.</summary>
internal readonly record struct VideoRateControlPlan(
    string Encoder,
    EncoderPreset Preset,
    int Crf,
    int? Bitrate,
    bool StrictQsvBuffer,
    bool IntelIhd,
    bool IntelI965);
