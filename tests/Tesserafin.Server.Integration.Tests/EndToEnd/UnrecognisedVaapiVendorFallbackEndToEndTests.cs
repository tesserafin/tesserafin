using System;
using Xunit;

namespace Tesserafin.Server.Integration.Tests.EndToEnd;

/// <summary>
/// #563: a VAAPI device whose driver the server does not recognise (here the NVDEC-backed VA-API
/// driver) still gets the software fallback. Its transcode opens the configured device like the
/// recognised vendors do, so a failure is judged as a hardware failure: <c>recovery: software</c>
/// and a software re-plan, instead of <c>recovery: none</c> and the end of playback.
/// </summary>
public sealed class UnrecognisedVaapiVendorFallbackEndToEndTests
    : HardwareFallbackSessionScenario, IClassFixture<UnrecognisedVaapiVendorFallbackEndToEndTests.UnrecognisedVaapiFactory>
{
    private readonly UnrecognisedVaapiFactory _factory;

    public UnrecognisedVaapiVendorFallbackEndToEndTests(UnrecognisedVaapiFactory factory)
        : base(factory)
    {
        _factory = factory;
    }

    /// <inheritdoc/>
    protected override void AssertHardwareAttempt(string command)
    {
        // The device the administrator configured, not whichever one libva would pick.
        Assert.Contains(FormattableString.Invariant($"-init_hw_device vaapi=va:{_factory.Device}"), command, StringComparison.Ordinal);
        Assert.Contains("-filter_hw_device va", command, StringComparison.Ordinal);
    }

    /// <summary>
    /// A host whose VAAPI device answers the vendor probe with a driver outside the recognised set.
    /// </summary>
#pragma warning disable CA1034 // Nested types should not be visible: the xUnit class fixture is part of this test.
    public sealed class UnrecognisedVaapiFactory : FailingVaapiFactory
    {
        /// <inheritdoc/>
        protected override string VaapiDriverLine => "VAAPI driver: VA-API NVDEC driver [direct backend].";
    }
#pragma warning restore CA1034
}
