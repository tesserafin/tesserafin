using Tesserafin.Model.Net;

namespace Tesserafin.Common.Net;

/// <summary>
/// The access from outside the home.
/// </summary>
public interface IRemoteAccess
{
    /// <summary>
    /// Describes how far it is.
    /// </summary>
    /// <returns>The description.</returns>
    RemoteAccessInfo GetInfo();

    /// <summary>
    /// Tries to get a certificate now, instead of at the next attempt.
    /// </summary>
    void Retry();
}
