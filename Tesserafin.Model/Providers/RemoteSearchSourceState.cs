namespace Tesserafin.Model.Providers;

/// <summary>What happened when a remote search asked one provider.</summary>
public enum RemoteSearchSourceState
{
    /// <summary>The provider answered. It may have found nothing.</summary>
    Answered = 0,

    /// <summary>The provider is turned off for this library.</summary>
    Disabled = 1,

    /// <summary>The provider has no API key.</summary>
    NotConfigured = 2,

    /// <summary>The provider refused its API key.</summary>
    KeyRejected = 3,

    /// <summary>The provider refused the request because there were too many.</summary>
    RateLimited = 4,

    /// <summary>The provider could not be reached or failed. The same search may work later.</summary>
    Failed = 5
}
