using System;

namespace Tesserafin.Controller.Webhooks;

/// <summary>
/// How a message to another application went.
/// </summary>
/// <param name="Date">When it was sent.</param>
/// <param name="Type">What it said, for example <c>playback.started</c>.</param>
/// <param name="Succeeded">Whether the application took it.</param>
/// <param name="StatusCode">The answer of the application, or <c>null</c> if there was none.</param>
public sealed record WebhookDelivery(DateTime Date, string Type, bool Succeeded, int? StatusCode);
