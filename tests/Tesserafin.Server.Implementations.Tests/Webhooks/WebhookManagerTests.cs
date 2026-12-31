using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Tesserafin.Controller.Webhooks;
using Tesserafin.Database.Implementations;
using Tesserafin.Database.Providers.Sqlite;
using Tesserafin.Server.Implementations.Webhooks;
using Xunit;

namespace Tesserafin.Server.Implementations.Tests.Webhooks;

/// <summary>
/// An application gets each message signed, in order, and again if it was not there.
/// </summary>
public sealed class WebhookManagerTests : IDisposable
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly DbContextOptions<TesserafinDbContext> _options;
    private readonly Applications _applications = new();
    private readonly TimerTimeProvider _time = new(jumps: true);

    public WebhookManagerTests()
    {
        _connection.Open();
        _options = new DbContextOptionsBuilder<TesserafinDbContext>().UseSqlite(_connection).Options;
        using var context = CreateContext();
        context.Database.EnsureCreated();
    }

    public void Dispose()
    {
        _applications.Dispose();
        _connection.Dispose();
    }

    [Fact]
    public void Sign_GivesTheValueOfTheStandardWebhooksLibraries()
        => Assert.Equal(
            "v1,g0hM9SsE+OTPJTGt/tmIKtSyZlE3uFJELVlNIOLJ1OE=",
            WebhookSignature.Sign("whsec_" + Convert.ToBase64String(Convert.FromHexString("31f290f6bf06298aab4f08d43c3f082cf648a362da2da4b0")), "msg_p5jXN8AQM9LWM0D4loKWxJek", 1614265330, "{\"test\": 2432232314}"u8.ToArray()));

    [Fact]
    public async Task Send_ReachesEveryApplicationInOrder_SignedWithItsOwnKey()
    {
        await using var manager = CreateManager();
        var lights = await manager.CreateAsync("Lights", new Uri("http://lights.test/hook"));
        var diary = await manager.CreateAsync("Diary", new Uri("http://diary.test/"));
        Assert.NotEqual(lights.Secret, diary.Secret);

        await manager.SendAsync("playback.started", new { Position = 12 });
        await manager.SendAsync("playback.stopped", new { Position = 90 });

        foreach (var application in new[] { lights, diary })
        {
            foreach (var (type, position) in new[] { ("playback.started", 12), ("playback.stopped", 90) })
            {
                var received = await _applications.NextAsync(new Uri(application.Url).Host);
                Assert.Equal(WebhookSignature.Sign(application.Secret!, received.Id, received.Timestamp, Encoding.UTF8.GetBytes(received.Body)), received.Signature);
                using var body = JsonDocument.Parse(received.Body);
                Assert.Equal(type, body.RootElement.GetProperty("type").GetString());
                Assert.Equal(position, body.RootElement.GetProperty("data").GetProperty("position").GetInt32());
                Assert.True(body.RootElement.GetProperty("timestamp").GetDateTimeOffset() <= _time.GetUtcNow());
            }
        }

        // The key is known once only, and all of it outlives the server.
        Assert.All(await manager.GetAllAsync(), application => Assert.Null(application.Secret));
        await using var restarted = CreateManager();
        Assert.Equal(["Lights", "Diary"], (await restarted.GetAllAsync()).Select(application => application.Name));
    }

    [Fact]
    public async Task Send_TriesAgainWithTheSameId_WhileTheApplicationIsAway()
    {
        await using var manager = CreateManager();
        await manager.CreateAsync("Lights", new Uri("http://lights.test/"));
        _applications.Answers["lights.test"] = new([null, HttpStatusCode.ServiceUnavailable, HttpStatusCode.OK]);

        await manager.SendAsync("playback.started", new { });
        await manager.SendAsync("playback.stopped", new { });

        var attempts = new List<Received>();
        for (var i = 0; i < 4; i++)
        {
            attempts.Add(await _applications.NextAsync("lights.test"));
        }

        Assert.Single(attempts.Take(3).Select(attempt => attempt.Id).Distinct());
        Assert.Equal([0L, 5, 35], attempts.Take(3).Select(attempt => attempt.Timestamp - attempts[0].Timestamp));
        Assert.Contains("playback.stopped", attempts[3].Body, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(HttpStatusCode.Gone, 1)]
    [InlineData(HttpStatusCode.Redirect, 1)]
    [InlineData(HttpStatusCode.InternalServerError, 4)]
    [InlineData((HttpStatusCode)1000, 1)] // There is no such answer: the handler fails as nothing should.
    public async Task Send_GivesUp(HttpStatusCode answer, int attempts)
    {
        await using var manager = CreateManager();
        await manager.CreateAsync("Lights", new Uri("http://lights.test/"));
        _applications.Answers["lights.test"] = new(Enumerable.Repeat<HttpStatusCode?>(answer, attempts));

        await manager.SendAsync("playback.started", new { });
        for (var i = 0; i < attempts; i++)
        {
            Assert.Contains("playback.started", (await _applications.NextAsync("lights.test")).Body, StringComparison.Ordinal);
        }

        // The next message is the next thing that the application hears.
        await manager.SendAsync("playback.stopped", new { });
        Assert.Contains("playback.stopped", (await _applications.NextAsync("lights.test")).Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Test_SaysHowItWent()
    {
        await using var manager = CreateManager();
        var application = await manager.CreateAsync("Lights", new Uri("http://lights.test/"));
        _applications.Answers["lights.test"] = new([null, HttpStatusCode.NotFound]);
        var cancellation = TestContext.Current.CancellationToken;

        Assert.Equal((false, null), Outcome(await manager.TestAsync(application.Id, cancellation)));
        Assert.Equal((false, 404), Outcome(await manager.TestAsync(application.Id, cancellation)));
        Assert.Equal((true, 200), Outcome(await manager.TestAsync(application.Id, cancellation)));
        Assert.Equal((true, 200), Outcome(Assert.Single(await manager.GetAllAsync()).LastDelivery));

        Assert.True(await manager.DeleteAsync(application.Id));
        Assert.False(await manager.DeleteAsync(application.Id));
        Assert.Null(await manager.TestAsync(application.Id, cancellation));
        Assert.Empty(await manager.GetAllAsync());

        static (bool Succeeded, int? StatusCode) Outcome(WebhookDelivery? delivery)
            => (delivery!.Succeeded, delivery.StatusCode);
    }

    private TesserafinDbContext CreateContext()
        => new(
            _options,
            NullLogger<TesserafinDbContext>.Instance,
            new SqliteDatabaseProvider(null!, NullLogger<SqliteDatabaseProvider>.Instance));

    private WebhookManager CreateManager()
    {
        var contexts = new Mock<IDbContextFactory<TesserafinDbContext>>();
        contexts.Setup(factory => factory.CreateDbContextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(CreateContext);
        var clients = new Mock<IHttpClientFactory>();
        clients.Setup(factory => factory.CreateClient(It.IsAny<string>())).Returns(() => new HttpClient(_applications, disposeHandler: false));
        return new(contexts.Object, clients.Object, _time, NullLogger<WebhookManager>.Instance);
    }

    private sealed record Received(string Id, long Timestamp, string Signature, string Body);

    /// <summary>
    /// The applications. Each one takes everything, unless the test says what it answers.
    /// </summary>
    private sealed class Applications : HttpMessageHandler
    {
        private readonly ConcurrentDictionary<string, Channel<Received>> _received = new(StringComparer.Ordinal);

        public ConcurrentDictionary<string, Queue<HttpStatusCode?>> Answers { get; } = new(StringComparer.Ordinal);

        public async Task<Received> NextAsync(string host)
            => await Of(host).Reader.ReadAsync(TestContext.Current.CancellationToken).AsTask().WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal("application/json", request.Content!.Headers.ContentType!.ToString());
            var host = request.RequestUri!.Host;
            var answer = Answers.TryGetValue(host, out var answers) && answers.TryDequeue(out var next) ? next : HttpStatusCode.OK;
            Of(host).Writer.TryWrite(new(
                request.Headers.GetValues("webhook-id").Single(),
                long.Parse(request.Headers.GetValues("webhook-timestamp").Single(), CultureInfo.InvariantCulture),
                request.Headers.GetValues("webhook-signature").Single(),
                await request.Content.ReadAsStringAsync(cancellationToken)));
            return answer is { } status ? new(status) : throw new HttpRequestException("nobody there");
        }

        private Channel<Received> Of(string host) => _received.GetOrAdd(host, _ => Channel.CreateUnbounded<Received>());
    }
}
