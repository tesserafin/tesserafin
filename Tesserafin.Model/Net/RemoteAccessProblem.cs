namespace Tesserafin.Model.Net;

/// <summary>
/// Why the server could not get a certificate.
/// </summary>
public enum RemoteAccessProblem
{
    /// <summary>
    /// The file or the password of the administrator's certificate is wrong.
    /// </summary>
    CertificateUnreadable = 0,

    /// <summary>
    /// Another program uses the HTTPS port of the server.
    /// </summary>
    PortInUse = 1,

    /// <summary>
    /// The server does not know its address on the Internet.
    /// </summary>
    NoPublicAddress = 2,

    /// <summary>
    /// Nothing answers on port 443 of the address outside.
    /// </summary>
    Unreachable = 3,

    /// <summary>
    /// Port 443 of the address outside leads to something else.
    /// </summary>
    AnotherServerAnswers = 4,

    /// <summary>
    /// The domain leads nowhere.
    /// </summary>
    DomainNotFound = 5,

    /// <summary>
    /// The certificate authority does not give a certificate for this name.
    /// </summary>
    Refused = 6,

    /// <summary>
    /// The certificate authority asks to wait.
    /// </summary>
    TooManyAttempts = 7,

    /// <summary>
    /// The certificate authority does not answer.
    /// </summary>
    AuthorityUnavailable = 8
}
