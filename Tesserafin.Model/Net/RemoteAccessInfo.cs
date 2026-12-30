using System;

namespace Tesserafin.Model.Net;

/// <summary>
/// The access from outside the home.
/// </summary>
public class RemoteAccessInfo
{
    /// <summary>
    /// Gets or sets how far it is.
    /// </summary>
    public RemoteAccessState State { get; set; }

    /// <summary>
    /// Gets or sets the address to use outside, once the server has a certificate for it.
    /// </summary>
    public string? Address { get; set; }

    /// <summary>
    /// Gets or sets the port of the server that port 443 of the router must lead to.
    /// </summary>
    public int Port { get; set; }

    /// <summary>
    /// Gets or sets what went wrong at the last attempt. With the state <see cref="RemoteAccessState.Ready"/>, the
    /// server still has a certificate but could not renew it.
    /// </summary>
    public RemoteAccessProblem? Problem { get; set; }

    /// <summary>
    /// Gets or sets what the certificate authority said about it.
    /// </summary>
    public string? Detail { get; set; }

    /// <summary>
    /// Gets or sets when the server tries again by itself.
    /// </summary>
    public DateTime? NextAttempt { get; set; }

    /// <summary>
    /// Gets or sets when the certificate expires.
    /// </summary>
    public DateTime? Expires { get; set; }
}
