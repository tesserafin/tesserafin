namespace Tesserafin.Server.Diagnostics.RemoteAccess;

/// <summary>
/// What the server's own HTTP listeners are configured to accept on.
/// </summary>
public enum BackendBindPosture
{
    /// <summary>Not a posture. The default value of the type, never emitted.</summary>
    None = 0,

    /// <summary>The server listens to its own machine only.</summary>
    LoopbackOnly = 1,

    /// <summary>The server listens on every interface.</summary>
    Wildcard = 2
}
