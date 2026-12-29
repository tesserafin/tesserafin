namespace Tesserafin.Controller.MediaEncoding;

/// <summary>
/// One conversion that the graphics card is asked to do, built the way a playback is.
/// </summary>
/// <param name="Name">What is tried, for the log.</param>
/// <param name="Command">The command, whose success is the answer.</param>
/// <param name="Proves">What is known once it has succeeded.</param>
public sealed record HardwareTrial(string Name, FfmpegCommand Command, HardwareVideoSupport Proves);
