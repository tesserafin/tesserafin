using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Tesserafin.Common.Configuration;
using Tesserafin.Controller.Adoption;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Library;
using Tesserafin.Data.Entities;
using Tesserafin.Database.Implementations;
using Tesserafin.Database.Providers.Sqlite;
using Tesserafin.Model.Adoption;
using Xunit;

namespace Tesserafin.Adoption.Tests;

/// <summary>
/// The session service against a real SQLite file and the fake Jellyfin, including the RFC-0010
/// secrets rule: the API key appears in no persisted column and no log line.
/// </summary>
public sealed class AdoptionServiceTests : IDisposable
{
    private readonly string _databasePath;
    private readonly DbContextOptions<TesserafinDbContext> _dbOptions;
    private readonly Mock<IDbContextFactory<TesserafinDbContext>> _factory = new();
    private readonly CapturingLogger _logger = new();

    public AdoptionServiceTests()
    {
        _databasePath = Path.Combine(Path.GetTempPath(), $"tesserafin-adoption-{Guid.NewGuid():N}.db");
        _dbOptions = new DbContextOptionsBuilder<TesserafinDbContext>().UseSqlite($"Data Source={_databasePath}").Options;
        using (var ctx = CreateDbContext())
        {
            ctx.Database.EnsureCreated();
        }

        _factory.Setup(f => f.CreateDbContext()).Returns(CreateDbContext);
        _factory.Setup(f => f.CreateDbContextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(CreateDbContext);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        File.Delete(_databasePath);
    }

    [Fact]
    public async Task CaptureAndPlan_KeepTheKeyOutOfEveryColumnAndLogLine()
    {
        var jellyfin = JellyfinCaptureTests.Library();
        using var service = CreateService(jellyfin);

        var started = await service.StartAsync(Guid.NewGuid(), AdoptionSource.Jellyfin, "http://192.168.1.10:8096/", FakeJellyfin.Key, Ct);
        Assert.Equal(AdoptionSessionState.Capturing, started.State);
        Assert.Equal("http://192.168.1.10:8096", started.SourceUrl);

        var session = await WaitAsync(service, started.Id);
        Assert.Equal(AdoptionSessionState.Captured, session.State);
        Assert.Equal("12.4.0", session.SourceVersion);
        Assert.Equal(600, session.ItemCount);
        Assert.Equal(2, session.SourceUsers.Count);
        Assert.Equal(2, session.SourceUsers.Single(u => u.Id == "u1").StateCount);
        Assert.All(session.SuggestedMapping!.Users, u => Assert.Equal(AdoptionUserAction.Create, u.Action));

        var plan = await service.PlanAsync(started.Id, session.SuggestedMapping, Ct);
        Assert.Equal(64, plan.Sha256.Length);
        Assert.Equal(2, plan.Accounts.Single(a => a.SourceUserId == "u1").Unmatched);
        var records = await service.GetPlanRecordsAsync(started.Id, "u1", AdoptionRecordCategory.Unmatched, 0, 10, Ct);
        Assert.Equal(2, records!.TotalRecordCount);

        // Same mapping, same capture, same target: same digest.
        Assert.Equal(plan.Sha256, (await service.PlanAsync(started.Id, session.SuggestedMapping, Ct)).Sha256);

        using var ctx = CreateDbContext();
        var row = await ctx.AdoptionSessions.AsNoTracking().SingleAsync(s => s.Id.Equals(started.Id), Ct);
        var capture = Gunzip(row.Capture!);
        var planBlob = Gunzip(row.Plan!);
        row.Capture = null;
        row.Plan = null;
        var persisted = string.Join(
            '\n',
            JsonSerializer.Serialize(row),
            Encoding.UTF8.GetString(capture),
            Encoding.UTF8.GetString(planBlob));
        Assert.Contains("Alice", persisted, StringComparison.Ordinal);
        Assert.DoesNotContain(FakeJellyfin.Key, persisted, StringComparison.Ordinal);
        Assert.DoesNotContain(FakeJellyfin.Key, JsonSerializer.Serialize(session), StringComparison.Ordinal);
        Assert.NotEmpty(_logger.Lines);
        Assert.DoesNotContain(_logger.Lines, l => l.Contains(FakeJellyfin.Key, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Plex_GoesTheSameWay_AndLeavesNoCopyOfItsDatabase()
    {
        var cache = Directory.CreateTempSubdirectory("tesserafin-adoption-cache-").FullName;
        try
        {
            var plex = new FakePlex();
            using var service = CreateService(plex, cache);

            var started = await service.StartAsync(Guid.NewGuid(), AdoptionSource.Plex, "http://192.168.1.10:32400", FakePlex.Token, Ct);
            var session = await WaitAsync(service, started.Id);

            Assert.Equal((AdoptionSource.Plex, AdoptionSessionState.Captured, "Living room", 4), (session.Source, session.State, session.SourceServerName, session.ItemCount));
            Assert.Equal(AdoptionSource.Plex, Assert.Single(await service.GetSessionsAsync(Ct)).Source);
            Assert.Equal([2, 1], session.SourceUsers.Select(u => u.StateCount));
            Assert.Equal(3, (await service.PlanAsync(started.Id, session.SuggestedMapping!, Ct)).StatusCounts[AdoptionRecordStatus.ItemUnmatched]);

            plex.Content = "CREATE TABLE other (id INTEGER)";
            var failed = await WaitAsync(service, (await service.StartAsync(Guid.NewGuid(), AdoptionSource.Plex, "http://192.168.1.10:32400", FakePlex.Token, Ct)).Id);
            Assert.Equal(AdoptionFailureReason.InvalidResponse, failed.Failure);

            var unknown = await Assert.ThrowsAsync<AdoptionRequestException>(() => service.StartAsync(Guid.NewGuid(), (AdoptionSource)7, "http://192.168.1.10:32400", FakePlex.Token, Ct));
            Assert.Equal("source-unknown", unknown.Code);

            Assert.Empty(Directory.EnumerateFileSystemEntries(cache));
            Assert.DoesNotContain(_logger.Lines, l => l.Contains(FakePlex.Token, StringComparison.Ordinal));
        }
        finally
        {
            Directory.Delete(cache, true);
        }
    }

    [Fact]
    public async Task WrongKey_FailsWithAFixedReason_AndLogsNoKey()
    {
        var jellyfin = JellyfinCaptureTests.Library();
        using var service = CreateService(jellyfin);
        const string Wrong = "wrong-fake-jellyfin-api-key";

        var started = await service.StartAsync(Guid.NewGuid(), AdoptionSource.Jellyfin, "http://192.168.1.10:8096", Wrong, Ct);
        var session = await WaitAsync(service, started.Id);

        Assert.Equal(AdoptionSessionState.Failed, session.State);
        Assert.Equal(AdoptionFailureReason.Unauthorized, session.Failure);
        Assert.DoesNotContain(_logger.Lines, l => l.Contains(Wrong, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Planning_BeforeCapture_IsAConflict()
    {
        using (var ctx = CreateDbContext())
        {
            ctx.AdoptionSessions.Add(new AdoptionSession { Id = Guid.NewGuid(), SourceUrl = "http://jellyfin:8096", State = (int)AdoptionSessionState.Failed });
            await ctx.SaveChangesAsync(Ct);
        }

        using var service = CreateService(new FakeJellyfin());
        var id = (await service.GetSessionsAsync(Ct)).Single().Id;

        var ex = await Assert.ThrowsAsync<AdoptionRequestException>(() => service.PlanAsync(id, new AdoptionMappingDto(), Ct));
        Assert.True(ex.IsConflict);
        await Assert.ThrowsAsync<AdoptionSessionNotFoundException>(() => service.PlanAsync(Guid.NewGuid(), new AdoptionMappingDto(), Ct));
    }

    [Fact]
    public async Task ACaptureLeftRunningByAStoppedServer_IsReportedInterrupted()
    {
        var id = Guid.NewGuid();
        using (var ctx = CreateDbContext())
        {
            ctx.AdoptionSessions.Add(new AdoptionSession { Id = id, SourceUrl = "http://jellyfin:8096", State = (int)AdoptionSessionState.Capturing, CreatedAt = DateTime.UtcNow });
            await ctx.SaveChangesAsync(Ct);
        }

        using var service = CreateService(new FakeJellyfin());
        var session = await service.GetSessionAsync(id, Ct);

        Assert.Equal(AdoptionSessionState.Failed, session!.State);
        Assert.Equal(AdoptionFailureReason.Interrupted, session.Failure);
        using var check = CreateDbContext();
        Assert.Equal((int)AdoptionSessionState.Failed, (await check.AdoptionSessions.SingleAsync(s => s.Id.Equals(id), Ct)).State);
    }

    [Fact]
    public async Task ExpiredSessions_AreDeletedWhenANewOneStarts()
    {
        var old = Guid.NewGuid();
        using (var ctx = CreateDbContext())
        {
            ctx.AdoptionSessions.Add(new AdoptionSession { Id = old, SourceUrl = "http://jellyfin:8096", State = (int)AdoptionSessionState.Planned, CreatedAt = DateTime.UtcNow.AddDays(-31) });
            await ctx.SaveChangesAsync(Ct);
        }

        using var service = CreateService(JellyfinCaptureTests.Library());
        var started = await service.StartAsync(Guid.NewGuid(), AdoptionSource.Jellyfin, "http://jellyfin:8096", FakeJellyfin.Key, Ct);
        await WaitAsync(service, started.Id);

        Assert.Null(await service.GetSessionAsync(old, Ct));
        Assert.True(await service.DeleteSessionAsync(started.Id, Ct));
        Assert.Empty(await service.GetSessionsAsync(Ct));
    }

    [Fact]
    public async Task Start_RefusesAPublicPlainHttpAddress_WithoutCreatingASession()
    {
        using var service = CreateService(new FakeJellyfin());

        var ex = await Assert.ThrowsAsync<AdoptionRequestException>(() => service.StartAsync(Guid.NewGuid(), AdoptionSource.Jellyfin, "http://jellyfin.example.com", FakeJellyfin.Key, Ct));

        Assert.Equal("source-url-https-required", ex.Code);
        Assert.Empty(await service.GetSessionsAsync(Ct));
    }

    private static byte[] Gunzip(byte[] value)
    {
        using var input = new MemoryStream(value);
        using var gzip = new System.IO.Compression.GZipStream(input, System.IO.Compression.CompressionMode.Decompress);
        using var output = new MemoryStream();
        gzip.CopyTo(output);
        return output.ToArray();
    }

    private static async Task<AdoptionSessionDto> WaitAsync(AdoptionService service, Guid id)
    {
        for (var i = 0; i < 400; i++)
        {
            var session = await service.GetSessionAsync(id, Ct);
            if (session!.State != AdoptionSessionState.Capturing)
            {
                return session;
            }

            await Task.Delay(25, Ct);
        }

        throw new TimeoutException("The capture did not finish.");
    }

    private AdoptionService CreateService(HttpMessageHandler source, string? cache = null)
    {
        var http = new Mock<IHttpClientFactory>();
        http.Setup(f => f.CreateClient(It.IsAny<string>())).Returns(() => new HttpClient(source, disposeHandler: false));
        var library = new Mock<ILibraryManager>();
        library.Setup(l => l.GetItemList(It.IsAny<InternalItemsQuery>())).Returns([]);
        var users = new Mock<IUserManager>();
        users.Setup(u => u.GetUsers()).Returns([]);
        var lifetime = new Mock<IHostApplicationLifetime>();
        lifetime.Setup(l => l.ApplicationStopping).Returns(CancellationToken.None);

        return new AdoptionService(
            _factory.Object,
            http.Object,
            library.Object,
            users.Object,
            Mock.Of<IUserDataManager>(),
            Mock.Of<ILibraryStructureReader>(),
            Mock.Of<IApplicationPaths>(paths => paths.CachePath == cache),
            _logger,
            TimeProvider.System,
            lifetime.Object);
    }

    private TesserafinDbContext CreateDbContext()
        => new(
            _dbOptions,
            NullLogger<TesserafinDbContext>.Instance,
            new SqliteDatabaseProvider(null!, NullLogger<SqliteDatabaseProvider>.Instance));

    private sealed class CapturingLogger : ILogger<AdoptionService>
    {
        public ConcurrentQueue<string> Lines { get; } = new();

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
            => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Lines.Enqueue(formatter(state, exception) + (exception is null ? string.Empty : "\n" + exception));
    }
}
