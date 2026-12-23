using System;

namespace Tesserafin.Controller.Session;

/// <summary>
/// Raises <see cref="DeviceLoggedOut"/> when a device's access token is revoked (#413): the one
/// thing about devices a consumer that ends what they hold open needs to know. The session manager
/// implements it.
/// </summary>
public interface IDeviceLoggedOutSource
{
    /// <summary>
    /// Occurs, synchronously, when a device's access token is revoked
    /// (<see cref="ISessionManager.Logout(Tesserafin.Data.Entities.Security.Device)"/>):
    /// after its capabilities are revoked and before the call returns, so what the device holds
    /// open can be ended by the time the revocation is answered.
    /// </summary>
    event EventHandler<DeviceLoggedOutEventArgs> DeviceLoggedOut;
}
