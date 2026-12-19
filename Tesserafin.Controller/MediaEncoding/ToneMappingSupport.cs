namespace Tesserafin.Controller.MediaEncoding;

/// <summary>Eligible tone mappers before the pipeline chooses one for its device and surface.</summary>
internal readonly record struct ToneMappingSupport(bool Gpu, bool Vulkan, bool IntelVpp, bool NativeVideoToolbox);
