using System;

namespace Tesserafin.Controller.Session;

/// <summary>
/// The authenticated identity asking to act on a session. Its rights are read when the action happens.
/// </summary>
/// <param name="UserId">The authenticated user's id, or an empty id for an API key.</param>
/// <param name="IsApiKey">Whether the request is authenticated by an API key.</param>
public readonly record struct SessionCaller(Guid UserId, bool IsApiKey);
