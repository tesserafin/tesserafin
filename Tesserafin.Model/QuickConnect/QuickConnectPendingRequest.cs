using System;

namespace Tesserafin.Model.QuickConnect;

/// <summary>
/// What a signed-in person sees before approving a Quick Connect code: the device that asked for it,
/// never its secret.
/// </summary>
/// <param name="DeviceName">The requesting device name.</param>
/// <param name="AppName">The requesting app name.</param>
/// <param name="AppVersion">The requesting app version.</param>
/// <param name="DateAdded">When the request was created (UTC).</param>
/// <param name="ExpiresAt">When the code stops being accepted (UTC).</param>
public sealed record QuickConnectPendingRequest(
    string DeviceName,
    string AppName,
    string AppVersion,
    DateTime DateAdded,
    DateTime ExpiresAt);
