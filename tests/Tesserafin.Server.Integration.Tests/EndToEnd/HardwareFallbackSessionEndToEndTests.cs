using Xunit;

namespace Tesserafin.Server.Integration.Tests.EndToEnd;

/// <summary>
/// #305 / #129 step 2 exit criterion: hardware-to-software fallback is kept on the Sessions path
/// after the legacy deletions, for a VAAPI device the server recognises (AMD, Mesa Gallium).
/// </summary>
public sealed class HardwareFallbackSessionEndToEndTests
    : HardwareFallbackSessionScenario, IClassFixture<HardwareFallbackSessionEndToEndTests.AmdVaapiFactory>
{
    public HardwareFallbackSessionEndToEndTests(AmdVaapiFactory factory)
        : base(factory)
    {
    }

    /// <summary>
    /// A host whose VAAPI device answers the vendor probe as AMD.
    /// </summary>
#pragma warning disable CA1034 // Nested types should not be visible: the xUnit class fixture is part of this test.
    public sealed class AmdVaapiFactory : FailingVaapiFactory
    {
        /// <inheritdoc/>
        protected override string VaapiDriverLine => "VAAPI driver: Mesa Gallium driver 24.2.8 for AMD Radeon Graphics.";
    }
#pragma warning restore CA1034
}
