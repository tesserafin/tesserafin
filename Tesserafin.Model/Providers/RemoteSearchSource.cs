namespace Tesserafin.Model.Providers;

/// <summary>A provider that a remote search could use.</summary>
/// <param name="Name">The provider name.</param>
/// <param name="State">What happened when it was asked.</param>
public sealed record RemoteSearchSource(string Name, RemoteSearchSourceState State);
