using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Mime;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Tesserafin.Common.Net;
using Tesserafin.Controller.Webhooks;
using Tesserafin.Data.Entities;
using Tesserafin.Database.Implementations;
using Tesserafin.Extensions;

namespace Tesserafin.Server.Implementations.Webhooks;

/// <summary>
/// Sends each application its messages one after the other, in the order in which things happened. An application
/// that does not answer keeps nobody else waiting.
/// </summary>
/// <param name="dbProvider">The database provider.</param>
/// <param name="httpClientFactory">The HTTP client factory.</param>
/// <param name="timeProvider">The time provider.</param>
/// <param name="logger">The logger.</param>
public sealed class WebhookManager(
    IDbContextFactory<TesserafinDbContext> dbProvider,
    IHttpClientFactory httpClientFactory,
    TimeProvider timeProvider,
    ILogger<WebhookManager> logger) : IWebhookManager, IAsyncDisposable
{
    /// <summary>
    /// How many messages wait for one application. The oldest one goes first when there are more.
    /// </summary>
    private const int QueueLength = 100;

    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    /// <summary>
    /// When to try again. What has just happened matters: lights that go down an hour after the film help nobody.
    /// </summary>
    private static readonly TimeSpan[] _retries = [TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(2)];

    /// <summary>
    /// How old a message can get while those before it are tried again.
    /// </summary>
    private static readonly TimeSpan _maxAge = TimeSpan.FromMinutes(5);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly CancellationTokenSource _shutdown = new();
    private ConcurrentDictionary<Guid, Target>? _targets;

    /// <inheritdoc />
    public async Task<IReadOnlyList<WebhookInfo>> GetAllAsync()
        => [.. (await GetTargetsAsync().ConfigureAwait(false)).Values.OrderBy(target => target.Webhook.DateCreated).Select(target => ToInfo(target))];

    /// <inheritdoc />
    public async Task<WebhookInfo> CreateAsync(string name, Uri url)
    {
        ArgumentNullException.ThrowIfNull(url);

        var targets = await GetTargetsAsync().ConfigureAwait(false);
        var webhook = new Webhook(name, url.AbsoluteUri, WebhookSignature.CreateSecret());
        var context = await dbProvider.CreateDbContextAsync().ConfigureAwait(false);
        await using (context.ConfigureAwait(false))
        {
            context.Webhooks.Add(webhook);
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        var target = Start(webhook);
        targets[webhook.Id] = target;
        return ToInfo(target) with { Secret = webhook.Secret };
    }

    /// <inheritdoc />
    public async Task<bool> DeleteAsync(Guid id)
    {
        var targets = await GetTargetsAsync().ConfigureAwait(false);
        var context = await dbProvider.CreateDbContextAsync().ConfigureAwait(false);
        await using (context.ConfigureAwait(false))
        {
            await context.Webhooks.Where(webhook => webhook.Id.Equals(id)).ExecuteDeleteAsync().ConfigureAwait(false);
        }

        if (!targets.TryRemove(id, out var target))
        {
            return false;
        }

        await target.DisposeAsync().ConfigureAwait(false);
        return true;
    }

    /// <inheritdoc />
    public async Task<WebhookDelivery?> TestAsync(Guid id, CancellationToken cancellationToken)
    {
        var targets = await GetTargetsAsync().ConfigureAwait(false);
        if (!targets.TryGetValue(id, out var target))
        {
            return null;
        }

        return await DeliverAsync(target, CreateMessage("webhook.test", new { }), cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task SendAsync(string type, object data)
    {
        var targets = await GetTargetsAsync().ConfigureAwait(false);
        if (targets.IsEmpty)
        {
            return;
        }

        var message = CreateMessage(type, data);
        foreach (var target in targets.Values)
        {
            target.Queue.Writer.TryWrite(message);
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await _shutdown.CancelAsync().ConfigureAwait(false);
        foreach (var target in _targets?.Values ?? [])
        {
            await target.DisposeAsync().ConfigureAwait(false);
        }

        _shutdown.Dispose();
        _gate.Dispose();
    }

    private static WebhookInfo ToInfo(Target target)
        => new(target.Webhook.Id, target.Webhook.Name, target.Webhook.Url, target.Webhook.DateCreated, target.LastDelivery);

    private async Task<ConcurrentDictionary<Guid, Target>> GetTargetsAsync()
    {
        if (_targets is not null)
        {
            return _targets;
        }

        await _gate.WaitAsync(_shutdown.Token).ConfigureAwait(false);
        try
        {
            if (_targets is null)
            {
                var context = await dbProvider.CreateDbContextAsync(_shutdown.Token).ConfigureAwait(false);
                await using (context.ConfigureAwait(false))
                {
                    var webhooks = await context.Webhooks.AsNoTracking().ToListAsync(_shutdown.Token).ConfigureAwait(false);
                    _targets = new(webhooks.Select(webhook => KeyValuePair.Create(webhook.Id, Start(webhook))));
                }
            }

            return _targets;
        }
        finally
        {
            _gate.Release();
        }
    }

    private Message CreateMessage(string type, object data)
    {
        var date = timeProvider.GetUtcNow().UtcDateTime;
        return new("msg_" + Guid.NewGuid().ToString("N"), type, date, JsonSerializer.SerializeToUtf8Bytes(new { type, timestamp = date, data }, _json));
    }

    private Target Start(Webhook webhook)
    {
        var target = new Target(webhook, CancellationTokenSource.CreateLinkedTokenSource(_shutdown.Token));
        target.Work = Task.Run(() => WorkAsync(target), CancellationToken.None);
        return target;
    }

    private async Task WorkAsync(Target target)
    {
        try
        {
            await foreach (var message in target.Queue.Reader.ReadAllAsync(target.Stop.Token).ConfigureAwait(false))
            {
                try
                {
                    await DeliverWithRetriesAsync(target, message).ConfigureAwait(false);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    // One message that goes wrong must not keep the application from hearing the next ones.
                    logger.LogError(exception, "{Type} could not be sent to the application {Name}", message.Type, target.LogName);
                }
            }
        }
        catch (OperationCanceledException) when (target.Stop.IsCancellationRequested)
        {
        }
    }

    private async Task DeliverWithRetriesAsync(Target target, Message message)
    {
        for (var attempt = 0; ; attempt++)
        {
            if (timeProvider.GetUtcNow().UtcDateTime - message.Date > _maxAge)
            {
                logger.LogWarning("{Type} is too old to be sent to the application {Name}", message.Type, target.LogName);
                return;
            }

            var delivery = await DeliverAsync(target, message, target.Stop.Token).ConfigureAwait(false);
            if (delivery.Succeeded)
            {
                return;
            }

            // An address that is gone, or that refuses the message for what it is, says the same a minute later.
            if (attempt == _retries.Length || !MayChange(delivery.StatusCode))
            {
                logger.LogWarning("The application {Name} did not take {Type}. Its last answer: {StatusCode}", target.LogName, message.Type, delivery.StatusCode);
                return;
            }

            await Task.Delay(_retries[attempt], timeProvider, target.Stop.Token).ConfigureAwait(false);
        }
    }

    private static bool MayChange(int? statusCode)
        => statusCode is null or >= 500 or (int)HttpStatusCode.RequestTimeout or (int)HttpStatusCode.TooManyRequests;

    /// <remarks>The address is never written to the log: for many applications it is the password.</remarks>
    private async Task<WebhookDelivery> DeliverAsync(Target target, Message message, CancellationToken cancellationToken)
    {
        // The time is that of the attempt: an application refuses a message whose signature is old.
        var now = timeProvider.GetUtcNow();
        var timestamp = now.ToUnixTimeSeconds();
        int? statusCode = null;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, target.Webhook.Url);
            request.Content = new ByteArrayContent(message.Body);
            request.Content.Headers.ContentType = new MediaTypeHeaderValue(MediaTypeNames.Application.Json);
            request.Headers.Add("webhook-id", message.Id);
            request.Headers.Add("webhook-timestamp", timestamp.ToString(CultureInfo.InvariantCulture));
            request.Headers.Add("webhook-signature", WebhookSignature.Sign(target.Webhook.Secret, message.Id, timestamp, message.Body));

            // What it answers is of no interest, and may be of any size.
            using var client = httpClientFactory.CreateClient(NamedClient.Webhooks);
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            statusCode = (int)response.StatusCode;
        }
        catch (HttpRequestException exception)
        {
            logger.LogDebug(exception, "No answer to {Type} from the application {Name}", message.Type, target.LogName);
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogDebug(exception, "No answer to {Type} from the application {Name}", message.Type, target.LogName);
        }

        return target.LastDelivery = new(now.UtcDateTime, message.Type, statusCode is >= 200 and < 300, statusCode);
    }

    private sealed record Message(string Id, string Type, DateTime Date, byte[] Body);

    private sealed class Target(Webhook webhook, CancellationTokenSource stop) : IAsyncDisposable
    {
        public Webhook Webhook { get; } = webhook;

        public string LogName { get; } = webhook.Name.ToSingleLogLine()!;

        public CancellationTokenSource Stop { get; } = stop;

        public Channel<Message> Queue { get; } = Channel.CreateBounded<Message>(new BoundedChannelOptions(QueueLength)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true
        });

        public Task Work { get; set; } = Task.CompletedTask;

        public WebhookDelivery? LastDelivery { get; set; }

        public async ValueTask DisposeAsync()
        {
            await Stop.CancelAsync().ConfigureAwait(false);
            await Work.ConfigureAwait(false);
            Stop.Dispose();
        }
    }
}
