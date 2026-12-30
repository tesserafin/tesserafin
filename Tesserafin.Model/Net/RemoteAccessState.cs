namespace Tesserafin.Model.Net;

/// <summary>
/// How far the access from outside the home is.
/// </summary>
public enum RemoteAccessState
{
    /// <summary>
    /// Only the devices of the home connect.
    /// </summary>
    Off = 0,

    /// <summary>
    /// The server is getting its certificate.
    /// </summary>
    Preparing = 1,

    /// <summary>
    /// The server has a certificate for its address outside. The authority that gave it reached the server there.
    /// </summary>
    Ready = 2,

    /// <summary>
    /// The server has no certificate that it can use.
    /// </summary>
    Failed = 3,

    /// <summary>
    /// The server uses the certificate of the administrator. It does not know whether it is reached from outside.
    /// </summary>
    OwnCertificate = 4,

    /// <summary>
    /// A reverse proxy has the certificate. The server does not know whether it is reached from outside.
    /// </summary>
    ReverseProxy = 5
}
