using System.Collections.Generic;
using Tesserafin.Controller.MediaEncoding;
using Tesserafin.Model.Entities;

namespace Tesserafin.Controller.Setup;

/// <summary>
/// What converts the videos since this start of the server, which tried it on a real clip.
/// </summary>
/// <param name="Backend">The hardware in use, or <see cref="HardwareAccelerationType.none"/> for the processor.</param>
/// <param name="Reason">Why, or <c>null</c> when the server has no FFmpeg.</param>
/// <param name="Failed">The hardware that was tried and did not work.</param>
public sealed record VideoConversionReport(
    HardwareAccelerationType Backend,
    HardwareSelectionReason? Reason,
    IReadOnlyList<HardwareAccelerationType> Failed);
