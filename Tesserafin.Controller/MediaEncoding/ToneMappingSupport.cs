namespace Tesserafin.Controller.MediaEncoding;

/// <summary>Eligible tone mappers before the pipeline chooses one for its device and surface.</summary>
/// <param name="Gpu">The general one of the device: OpenCL, CUDA or Metal.</param>
/// <param name="Vulkan">Vulkan, through libplacebo.</param>
/// <param name="IntelVpp">The video processor of Intel.</param>
/// <param name="NativeVideoToolbox">VideoToolbox itself.</param>
public readonly record struct ToneMappingSupport(bool Gpu, bool Vulkan, bool IntelVpp, bool NativeVideoToolbox)
{
    /// <summary>
    /// Gets a value indicating whether there is at least one.
    /// </summary>
    public bool Any => Gpu || Vulkan || IntelVpp || NativeVideoToolbox;
}
