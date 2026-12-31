using System;

namespace Tesserafin.Controller.Webhooks;

/// <summary>
/// An application that is told what happens on the server.
/// </summary>
/// <param name="Id">The id.</param>
/// <param name="Name">What the administrator calls it.</param>
/// <param name="Url">Its address.</param>
/// <param name="DateCreated">The day it was added.</param>
/// <param name="LastDelivery">How the last message went, since the server started.</param>
/// <param name="Secret">The key that signs the messages, in the answer that creates it only.</param>
public sealed record WebhookInfo(Guid Id, string Name, string Url, DateTime DateCreated, WebhookDelivery? LastDelivery, string? Secret = null);
