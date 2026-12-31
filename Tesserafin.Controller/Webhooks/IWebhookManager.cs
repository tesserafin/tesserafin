using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Tesserafin.Controller.Webhooks;

/// <summary>
/// Tells other applications what happens on the server, with the signature of the Standard Webhooks.
/// </summary>
public interface IWebhookManager
{
    /// <summary>
    /// Gets the applications.
    /// </summary>
    /// <returns>The applications, without their keys.</returns>
    Task<IReadOnlyList<WebhookInfo>> GetAllAsync();

    /// <summary>
    /// Adds an application.
    /// </summary>
    /// <param name="name">What to call it.</param>
    /// <param name="url">Its address.</param>
    /// <returns>The application, with its key.</returns>
    Task<WebhookInfo> CreateAsync(string name, Uri url);

    /// <summary>
    /// Forgets an application, and what waits to be sent to it.
    /// </summary>
    /// <param name="id">The id.</param>
    /// <returns>Whether there was one.</returns>
    Task<bool> DeleteAsync(Guid id);

    /// <summary>
    /// Sends one application a message that says nothing, and waits for the answer.
    /// </summary>
    /// <param name="id">The id.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>How it went, or <c>null</c> without such an application.</returns>
    Task<WebhookDelivery?> TestAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// Queues a message for every application. It does not wait for them.
    /// </summary>
    /// <param name="type">What happened, for example <c>playback.started</c>.</param>
    /// <param name="data">The particulars.</param>
    /// <returns>A task that ends once the message is queued.</returns>
    Task SendAsync(string type, object data);
}
