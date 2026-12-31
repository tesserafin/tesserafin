using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Data.Common;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Tesserafin.Common.Configuration;
using Tesserafin.Controller.Adoption;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Entities.Movies;
using Tesserafin.Controller.Library;
using Tesserafin.Data.Entities;
using Tesserafin.Database.Implementations;
using Tesserafin.Database.Providers.Sqlite;
using Tesserafin.Model.Adoption;
using Tesserafin.Model.Dto;
using Tesserafin.Model.Entities;
using Tesserafin.Model.Users;
using Xunit;

namespace Tesserafin.Adoption.Tests;

/// <summary>
/// RFC-0010 S4 against a real SQLite file: compare-and-write with the journal in the same
/// transaction, idempotent resume, rollback from the journal after a restart, account creation
/// rules, and no password anywhere persisted or logged.
/// </summary>
public sealed class AdoptionApplyTests : IDisposable
{
    private const string AdminSource = "jf-admin";
    private const string MemberSource = "jf-member";
    private const string MemberPassword = "member-secret-pass-1";

    private static readonly DateTime _watched = new(2025, 3, 4, 5, 6, 7, DateTimeKind.Utc);

    private readonly string _databasePath;
    private readonly DbContextOptions<TesserafinDbContext> _dbOptions;
    private readonly Mock<IDbContextFactory<TesserafinDbContext>> _factory = new();
    private readonly CapturingLogger _logger = new();
    private readonly Guid _admin = Guid.NewGuid();
    private readonly Guid _library = Guid.NewGuid();
    private readonly Movie _empty = new() { Id = Guid.NewGuid(), Name = "Empty" };
    private readonly Movie _emptyRow = new() { Id = Guid.NewGuid(), Name = "Empty row" };
    private readonly Movie _watchedMeanwhile = new() { Id = Guid.NewGuid(), Name = "Watched meanwhile" };
    private readonly Movie _forMember = new() { Id = Guid.NewGuid(), Name = "For member" };
    private readonly Dictionary<Guid, User> _users = [];
    private readonly ConcurrentQueue<string> _passwords = new();
    private readonly ConcurrentQueue<UserPolicy> _policies = new();
    private readonly Mock<IUserDataManager> _userData = new();

    public AdoptionApplyTests()
    {
        _databasePath = Path.Combine(Path.GetTempPath(), $"tesserafin-adoption-apply-{Guid.NewGuid():N}.db");

        // User data rows reference users and items; this suite has no library, so foreign keys are off.
        _dbOptions = new DbContextOptionsBuilder<TesserafinDbContext>().UseSqlite($"Data Source={_databasePath};Foreign Keys=False").Options;
        using (var ctx = CreateDbContext())
        {
            ctx.Database.EnsureCreated();
        }

        _factory.Setup(f => f.CreateDbContext()).Returns(CreateDbContext);
        _factory.Setup(f => f.CreateDbContextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(CreateDbContext);
        _users[_admin] = new User("admin") { Id = _admin };
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        File.Delete(_databasePath);
    }

    [Fact]
    public async Task Apply_WritesOnlyWhereTheTargetIsStillEmpty_AndJournalsEveryRecord()
    {
        var sessionId = await SeedPlanAsync();
        await SeedRowAsync(_emptyRow.Id, _admin, rating: 7.5);

        // After the plan was built, the viewer watched this one in Tesserafin.
        await SeedRowAsync(_watchedMeanwhile.Id, _admin, played: true);

        var service = CreateService();
        var plan = await service.GetPlanAsync(sessionId, Ct);
        await service.ApplyAsync(sessionId, NewMember(plan!.Sha256), Ct);
        var session = await WaitAsync(service, sessionId, AdoptionSessionState.Applying);

        Assert.Equal(AdoptionSessionState.Applied, session.State);
        Assert.Equal(4, session.Progress);

        await using var db = CreateDbContext();
        var empty = await db.UserData.SingleAsync(d => d.ItemId.Equals(_empty.Id), Ct);
        Assert.True(empty.Played);
        Assert.Equal(2, empty.PlayCount);
        Assert.Equal(_watched, DateTime.SpecifyKind(empty.LastPlayedDate!.Value, DateTimeKind.Utc));

        var emptyRow = await db.UserData.SingleAsync(d => d.ItemId.Equals(_emptyRow.Id), Ct);
        Assert.True(emptyRow.IsFavorite);
        Assert.Equal(7.5, emptyRow.Rating);

        var meanwhile = await db.UserData.SingleAsync(d => d.ItemId.Equals(_watchedMeanwhile.Id), Ct);
        Assert.True(meanwhile.Played);
        Assert.Equal(0, meanwhile.PlaybackPositionTicks);

        var journal = await db.AdoptionJournal.Where(j => j.SessionId.Equals(sessionId)).ToListAsync(Ct);
        Assert.Equal(4, journal.Count);
        Assert.Equal((int)AdoptionApplyOutcome.TargetChanged, journal.Single(j => j.ItemId.Equals(_watchedMeanwhile.Id)).Outcome);
        Assert.Equal(3, journal.Count(j => j.Outcome == (int)AdoptionApplyOutcome.Imported));

        var report = await service.GetReportAsync(sessionId, Ct);
        var admin = report!.Accounts.Single(a => a.SourceUserId == AdminSource);
        Assert.Equal(2, admin.Imported);
        Assert.Equal(1, admin.Conflict);
        Assert.Equal(1, admin.Ignored);
        var member = report.Accounts.Single(a => a.SourceUserId == MemberSource);
        Assert.True(member.AccountCreated);
        Assert.Equal(1, member.Imported);
    }

    [Fact]
    public async Task EveryWrite_IsReloadedOntoTheLibrarysSharedItem()
    {
        var sessionId = await SeedPlanAsync();
        var forgotten = new ConcurrentQueue<BaseItem>();
        _userData.Setup(u => u.ForgetCachedUserData(It.IsAny<Guid>(), It.IsAny<BaseItem>()))
            .Callback((Guid _, BaseItem item) => forgotten.Enqueue(item));
        var service = CreateService();
        var plan = await service.GetPlanAsync(sessionId, Ct);
        await service.ApplyAsync(sessionId, NewMember(plan!.Sha256), Ct);
        await WaitAsync(service, sessionId, AdoptionSessionState.Applying);

        // The very instances the library hands every endpoint, not copies of them.
        var shared = new BaseItem[] { _empty, _emptyRow, _watchedMeanwhile, _forMember };
        Assert.Equal(4, forgotten.Count);
        Assert.All(forgotten, item => Assert.Contains(shared, s => ReferenceEquals(s, item)));
    }

    /// <summary>
    /// The page of the import asks for the state all the time: also while the import ends.
    /// </summary>
    /// <returns>A task that ends with the test.</returns>
    [Fact]
    public async Task AskingForTheState_WhileTheImportEnds_NeverSaysItWasInterrupted()
    {
        var sessionId = await SeedPlanAsync();
        using var written = new ManualResetEventSlim();
        using var mayEnd = new ManualResetEventSlim();
        _userData.Setup(u => u.ForgetCachedUserData(It.IsAny<Guid>(), It.IsAny<BaseItem>())).Callback(() =>
        {
            written.Set();
            mayEnd.Wait(Ct);
        });
        var service = CreateService();
        var plan = await service.GetPlanAsync(sessionId, Ct);
        await service.ApplyAsync(sessionId, NewMember(plan!.Sha256), Ct);
        Assert.True(written.Wait(TimeSpan.FromSeconds(10), Ct));

        // The state is read, then the import ends, then the answer is made.
        var options = new DbContextOptionsBuilder<TesserafinDbContext>(_dbOptions).AddInterceptors(new AfterFirstRead(() =>
        {
            mayEnd.Set();
            Assert.True(SpinWait.SpinUntil(() => _logger.Lines.Any(l => l.EndsWith("applied", StringComparison.Ordinal)), TimeSpan.FromSeconds(10)));
            Thread.Sleep(200);
        })).Options;
        _factory.Setup(f => f.CreateDbContextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() =>
            Interlocked.Exchange(ref options, null) is { } first ? CreateDbContext(first) : CreateDbContext());

        Assert.Equal(AdoptionSessionState.Applying, (await service.GetSessionAsync(sessionId, Ct))!.State);
        Assert.Equal(AdoptionSessionState.Applied, (await service.GetSessionAsync(sessionId, Ct))!.State);
    }

    [Fact]
    public async Task ApplyingAgain_AfterAnInterruption_WritesNothingTwice()
    {
        var sessionId = await SeedPlanAsync();
        var service = CreateService();
        var plan = await service.GetPlanAsync(sessionId, Ct);
        await service.ApplyAsync(sessionId, NewMember(plan!.Sha256), Ct);
        await WaitAsync(service, sessionId, AdoptionSessionState.Applying);
        var before = await SnapshotAsync();
        var created = _users.Count;

        // As if the server stopped before marking the session applied.
        await using (var db = CreateDbContext())
        {
            await db.AdoptionSessions.Where(s => s.Id.Equals(sessionId))
                .ExecuteUpdateAsync(u => u.SetProperty(s => s.State, (int)AdoptionSessionState.Applying), Ct);
        }

        var restarted = CreateService();
        Assert.Equal(AdoptionSessionState.ApplyInterrupted, (await restarted.GetSessionAsync(sessionId, Ct))!.State);

        // The member account exists already: no password is asked for it again.
        await restarted.ApplyAsync(sessionId, new AdoptionApplyDto { PlanSha256 = plan.Sha256 }, Ct);
        Assert.Equal(AdoptionSessionState.Applied, (await WaitAsync(restarted, sessionId, AdoptionSessionState.Applying)).State);

        Assert.Equal(before, await SnapshotAsync());
        Assert.Equal(created, _users.Count);
        await using var check = CreateDbContext();
        Assert.Equal(4, await check.AdoptionJournal.CountAsync(Ct));
    }

    [Fact]
    public async Task Rollback_AfterARestart_RestoresWhatStillHoldsTheImport_AndKeepsWhatChanged()
    {
        var sessionId = await SeedPlanAsync();
        await SeedRowAsync(_emptyRow.Id, _admin, rating: 7.5);
        var service = CreateService();
        var plan = await service.GetPlanAsync(sessionId, Ct);
        await service.ApplyAsync(sessionId, NewMember(plan!.Sha256), Ct);
        await WaitAsync(service, sessionId, AdoptionSessionState.Applying);
        var memberId = _users.Keys.Single(id => !id.Equals(_admin));

        // After the import the member resumed further: that record is theirs now.
        await using (var db = CreateDbContext())
        {
            await db.UserData.Where(d => d.ItemId.Equals(_forMember.Id) && d.UserId.Equals(memberId))
                .ExecuteUpdateAsync(u => u.SetProperty(d => d.PlaybackPositionTicks, 900_000_000L), Ct);
        }

        _users[memberId].LastLoginDate = DateTime.UtcNow;

        var restarted = CreateService();
        await restarted.RollbackAsync(sessionId, Ct);
        var session = await WaitAsync(restarted, sessionId, AdoptionSessionState.RollingBack);
        Assert.Equal(AdoptionSessionState.RolledBack, session.State);

        await using var check = CreateDbContext();
        Assert.False(await check.UserData.AnyAsync(d => d.ItemId.Equals(_empty.Id), Ct));
        var emptyRow = await check.UserData.SingleAsync(d => d.ItemId.Equals(_emptyRow.Id), Ct);
        Assert.False(emptyRow.IsFavorite);
        Assert.Equal(7.5, emptyRow.Rating);
        Assert.Equal(900_000_000L, (await check.UserData.SingleAsync(d => d.ItemId.Equals(_forMember.Id), Ct)).PlaybackPositionTicks);

        // The member signed in, so the account is kept.
        Assert.True(_users.ContainsKey(memberId));
        var report = await restarted.GetReportAsync(sessionId, Ct);
        var admin = report!.Accounts.Single(a => a.SourceUserId == AdminSource);
        Assert.Equal(3, admin.RolledBack);
        var member = report.Accounts.Single(a => a.SourceUserId == MemberSource);
        Assert.Equal(1, member.ChangedSinceImport);
        Assert.Equal(AdoptionRollbackOutcome.ChangedSinceImport, member.AccountRollback);
        Assert.NotNull(report.RolledBackAt);
    }

    [Fact]
    public async Task Rollback_DeletesACreatedAccountNobodyUsed()
    {
        var sessionId = await SeedPlanAsync();
        var service = CreateService();
        var plan = await service.GetPlanAsync(sessionId, Ct);
        await service.ApplyAsync(sessionId, NewMember(plan!.Sha256), Ct);
        await WaitAsync(service, sessionId, AdoptionSessionState.Applying);

        await service.RollbackAsync(sessionId, Ct);
        await WaitAsync(service, sessionId, AdoptionSessionState.RollingBack);

        Assert.Equal([_admin], _users.Keys);
        var report = await service.GetReportAsync(sessionId, Ct);
        Assert.Equal(AdoptionRollbackOutcome.Restored, report!.Accounts.Single(a => a.SourceUserId == MemberSource).AccountRollback);
    }

    [Fact]
    public async Task ANewAccount_IsNeverAnAdministrator_SeesOnlyTheChosenLibraries_AndIsEnabledLast()
    {
        var sessionId = await SeedPlanAsync();
        var service = CreateService();
        var plan = await service.GetPlanAsync(sessionId, Ct);
        await service.ApplyAsync(sessionId, NewMember(plan!.Sha256, _library), Ct);
        await WaitAsync(service, sessionId, AdoptionSessionState.Applying);

        var policies = _policies.ToArray();
        Assert.Equal(2, policies.Length);
        Assert.All(policies, p => Assert.False(p.IsAdministrator));
        Assert.All(policies, p => Assert.False(p.EnableAllFolders));
        Assert.All(policies, p => Assert.Equal([_library], p.EnabledFolders));
        Assert.True(policies[0].IsDisabled);
        Assert.False(policies[1].IsDisabled);
        Assert.Equal([MemberPassword], _passwords);
    }

    [Fact]
    public async Task ThePassword_AppearsInNoColumnAndNoLogLine()
    {
        var sessionId = await SeedPlanAsync();
        var service = CreateService();
        var plan = await service.GetPlanAsync(sessionId, Ct);
        await service.ApplyAsync(sessionId, NewMember(plan!.Sha256), Ct);
        await WaitAsync(service, sessionId, AdoptionSessionState.Applying);
        await service.GetReportAsync(sessionId, Ct);

        await using var db = CreateDbContext();
        var everything = string.Join(
            '\n',
            (await db.AdoptionSessions.AsNoTracking().ToListAsync(Ct)).Select(s => JsonSerializer.Serialize(s) + Gunzip(s.Plan) + Gunzip(s.Capture))
                .Concat((await db.AdoptionJournal.AsNoTracking().ToListAsync(Ct)).Select(j => JsonSerializer.Serialize(j)))
                .Concat((await db.AdoptionCreatedAccounts.AsNoTracking().ToListAsync(Ct)).Select(a => JsonSerializer.Serialize(a)))
                .Concat(_logger.Lines));
        Assert.Contains(MemberSource, everything, StringComparison.Ordinal);
        Assert.DoesNotContain(MemberPassword, everything, StringComparison.Ordinal);
        Assert.Equal([MemberPassword], _passwords);
    }

    [Theory]
    [InlineData("short", "new-account-password-weak")]
    [InlineData("MEMBER-ACCOUNT", "new-account-password-weak")]
    public async Task AWeakPassword_IsRefused(string password, string code)
    {
        var sessionId = await SeedPlanAsync();
        var service = CreateService();
        var plan = await service.GetPlanAsync(sessionId, Ct);
        var request = new AdoptionApplyDto
        {
            PlanSha256 = plan!.Sha256,
            NewAccounts = [new AdoptionNewAccountDto { SourceUserId = MemberSource, Password = password }]
        };
        Assert.Equal(code, (await Assert.ThrowsAsync<AdoptionRequestException>(() => service.ApplyAsync(sessionId, request, Ct))).Code);
        Assert.Equal(AdoptionSessionState.Planned, (await service.GetSessionAsync(sessionId, Ct))!.State);
    }

    [Fact]
    public async Task TheNewAccounts_MustBeExactlyThoseToCreate_WithKnownLibraries_AndOwnPasswords()
    {
        var sessionId = await SeedPlanAsync(secondMember: true);
        var service = CreateService();
        var sha = (await service.GetPlanAsync(sessionId, Ct))!.Sha256;
        var other = new AdoptionNewAccountDto { SourceUserId = "jf-second", Password = "second-secret-pass" };

        async Task<string> RefusalAsync(params AdoptionNewAccountDto[] accounts)
            => (await Assert.ThrowsAsync<AdoptionRequestException>(
                () => service.ApplyAsync(sessionId, new AdoptionApplyDto { PlanSha256 = sha, NewAccounts = accounts }, Ct))).Code;

        Assert.Equal("new-account-missing", await RefusalAsync(other));
        Assert.Equal("new-account-unexpected", await RefusalAsync(other, NewMember(sha).NewAccounts[0], new AdoptionNewAccountDto { SourceUserId = AdminSource, Password = "admin-secret-pass" }));
        Assert.Equal("new-account-password-shared", await RefusalAsync(other, new AdoptionNewAccountDto { SourceUserId = MemberSource, Password = other.Password }));
        Assert.Equal("new-account-library-unknown", await RefusalAsync(other, new AdoptionNewAccountDto { SourceUserId = MemberSource, Password = MemberPassword, LibraryIds = [Guid.NewGuid()] }));
    }

    [Fact]
    public async Task AChangedPlan_IsRefused_AndASessionWithChanges_CannotBeDeleted()
    {
        var sessionId = await SeedPlanAsync();
        var service = CreateService();
        var refused = await Assert.ThrowsAsync<AdoptionRequestException>(() => service.ApplyAsync(sessionId, NewMember(new string('0', 64)), Ct));
        Assert.Equal("plan-changed", refused.Code);
        Assert.True(refused.IsConflict);

        var plan = await service.GetPlanAsync(sessionId, Ct);
        await service.ApplyAsync(sessionId, NewMember(plan!.Sha256), Ct);
        await WaitAsync(service, sessionId, AdoptionSessionState.Applying);
        Assert.Equal("session-has-changes", (await Assert.ThrowsAsync<AdoptionRequestException>(() => service.DeleteSessionAsync(sessionId, Ct))).Code);
        Assert.Equal("session-not-planned", (await Assert.ThrowsAsync<AdoptionRequestException>(() => service.ApplyAsync(sessionId, NewMember(plan.Sha256), Ct))).Code);

        await service.RollbackAsync(sessionId, Ct);
        await WaitAsync(service, sessionId, AdoptionSessionState.RollingBack);
        Assert.True(await service.DeleteSessionAsync(sessionId, Ct));
    }

    [Fact]
    public async Task Records_CarryTheirOutcome_AndTheirFinalCategory()
    {
        var sessionId = await SeedPlanAsync();
        await SeedRowAsync(_watchedMeanwhile.Id, _admin, played: true);
        var service = CreateService();
        var plan = await service.GetPlanAsync(sessionId, Ct);
        await service.ApplyAsync(sessionId, NewMember(plan!.Sha256), Ct);
        await WaitAsync(service, sessionId, AdoptionSessionState.Applying);

        var conflicts = await service.GetPlanRecordsAsync(sessionId, AdminSource, AdoptionRecordCategory.Conflict, 0, 100, Ct);
        var record = Assert.Single(conflicts!.Items);
        Assert.Equal(AdoptionApplyOutcome.TargetChanged, record.ApplyOutcome);
        Assert.Equal(_watchedMeanwhile.Id, record.TargetItemId);
    }

    private static AdoptionApplyDto NewMember(string sha, params Guid[] libraries)
        => new()
        {
            PlanSha256 = sha,
            NewAccounts = [new AdoptionNewAccountDto { SourceUserId = MemberSource, Password = MemberPassword, LibraryIds = libraries }]
        };

    private static string Gunzip(byte[]? value)
    {
        if (value is null)
        {
            return string.Empty;
        }

        using var gzip = new GZipStream(new MemoryStream(value), CompressionMode.Decompress);
        using var reader = new StreamReader(gzip);
        return reader.ReadToEnd();
    }

    private static AdoptionPlanRecordDto Import(string user, Movie item, AdoptionUserStateDto state)
        => new()
        {
            SourceUserId = user,
            SourceItemId = item.Id.ToString("N"),
            SourceItemName = item.Name,
            TargetItemId = item.Id,
            Status = AdoptionRecordStatus.Import,
            Category = AdoptionRecordCategory.Import,
            SourceState = state
        };

    private static async Task<AdoptionSessionDto> WaitAsync(AdoptionService service, Guid id, AdoptionSessionState running)
    {
        // Without a pause: another operation can start as soon as this one says that it is over.
        var asked = Stopwatch.StartNew();
        while (asked.Elapsed < TimeSpan.FromSeconds(10))
        {
            var session = await service.GetSessionAsync(id, Ct);
            if (session!.State != running)
            {
                return session;
            }
        }

        throw new TimeoutException("The operation did not finish.");
    }

    /// <summary>
    /// A planned session: the admin maps to the existing admin with three importable records and one
    /// ignored; the member gets a new account and one importable record.
    /// </summary>
    private async Task<Guid> SeedPlanAsync(bool secondMember = false)
    {
        var records = new List<AdoptionPlanRecordDto>
        {
            Import(AdminSource, _empty, new AdoptionUserStateDto { Played = true, PlayCount = 2, LastPlayedDate = _watched }),
            Import(AdminSource, _emptyRow, new AdoptionUserStateDto { IsFavorite = true }),
            Import(AdminSource, _watchedMeanwhile, new AdoptionUserStateDto { PlaybackPositionTicks = 300_000_000 }),
            new()
            {
                SourceUserId = AdminSource,
                SourceItemId = "unchanged",
                Status = AdoptionRecordStatus.Unchanged,
                Category = AdoptionRecordCategory.Ignored
            },
            Import(MemberSource, _forMember, new AdoptionUserStateDto { PlaybackPositionTicks = 200_000_000 })
        };
        var accounts = new List<AdoptionPlanAccountDto>
        {
            new() { SourceUserId = AdminSource, SourceName = "admin", Action = AdoptionUserAction.Map, TargetUserId = _admin, Import = 3, Ignored = 1 },
            new() { SourceUserId = MemberSource, SourceName = "member", Action = AdoptionUserAction.Create, NewAccountName = "member-account", Import = 1 }
        };
        if (secondMember)
        {
            accounts.Add(new() { SourceUserId = "jf-second", SourceName = "second", Action = AdoptionUserAction.Create, NewAccountName = "second" });
        }

        var id = Guid.NewGuid();
        var summary = new AdoptionPlanDto { SessionId = id, Sha256 = Convert.ToHexStringLower(Guid.NewGuid().ToByteArray()).PadRight(64, '0'), BuiltAt = DateTime.UtcNow, Accounts = accounts };
        await using var db = CreateDbContext();
        db.AdoptionSessions.Add(new AdoptionSession
        {
            Id = id,
            CreatedByUserId = _admin,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow,
            State = (int)AdoptionSessionState.Planned,
            SourceUrl = "http://jellyfin.lan:8096",
            Plan = AdoptionService.Compress(records),
            PlanSummary = JsonSerializer.Serialize(summary),
            PlanSha256 = summary.Sha256
        });
        await db.SaveChangesAsync(Ct);
        return id;
    }

    private async Task SeedRowAsync(Guid itemId, Guid userId, bool played = false, double? rating = null)
    {
        await using var db = CreateDbContext();
        db.UserData.Add(new UserData { ItemId = itemId, Item = null, UserId = userId, User = null, CustomDataKey = itemId.ToString(), Played = played, Rating = rating });
        await db.SaveChangesAsync(Ct);
    }

    private async Task<string> SnapshotAsync()
    {
        await using var db = CreateDbContext();
        var rows = await db.UserData.AsNoTracking().OrderBy(d => d.ItemId).ThenBy(d => d.UserId).ToListAsync(Ct);
        return string.Join('\n', rows.Select(r => $"{r.ItemId}/{r.UserId}/{r.CustomDataKey}/{r.Played}/{r.PlayCount}/{r.IsFavorite}/{r.PlaybackPositionTicks}/{r.LastPlayedDate:O}"));
    }

    private AdoptionService CreateService()
    {
        var movies = new[] { _empty, _emptyRow, _watchedMeanwhile, _forMember };
        var library = new Mock<ILibraryManager>();
        library.Setup(l => l.GetItemById(It.IsAny<Guid>())).Returns((Guid id) => movies.FirstOrDefault(m => m.Id.Equals(id)));

        var users = new Mock<IUserManager>();
        users.Setup(u => u.GetUserById(It.IsAny<Guid>())).Returns((Guid id) => _users.GetValueOrDefault(id));
        users.Setup(u => u.GetUserByName(It.IsAny<string>())).Returns((string name) => _users.Values.FirstOrDefault(u => u.Username == name));
        users.Setup(u => u.CreateUserAsync(It.IsAny<string>())).ReturnsAsync((string name) =>
        {
            var user = new User(name) { Id = Guid.NewGuid() };
            _users[user.Id] = user;
            return user;
        });
        users.Setup(u => u.GetUserDto(It.IsAny<User>(), It.IsAny<string?>()))
            .Returns(() => new UserDto { Policy = new UserPolicy { EnableAllFolders = true, IsAdministrator = true } });
        users.Setup(u => u.UpdatePolicyAsync(It.IsAny<Guid>(), It.IsAny<UserPolicy>()))
            .Callback((Guid _, UserPolicy p) => _policies.Enqueue(new UserPolicy
            {
                IsAdministrator = p.IsAdministrator,
                IsDisabled = p.IsDisabled,
                EnableAllFolders = p.EnableAllFolders,
                EnabledFolders = p.EnabledFolders
            }))
            .Returns(Task.CompletedTask);
        users.Setup(u => u.ChangePassword(It.IsAny<Guid>(), It.IsAny<string>(), true))
            .Callback((Guid _, string password, bool _) => _passwords.Enqueue(password))
            .Returns(Task.CompletedTask);
        users.Setup(u => u.DeleteUserAsync(It.IsAny<Guid>())).Callback((Guid id) => _users.Remove(id)).Returns(Task.CompletedTask);

        var structure = new Mock<ILibraryStructureReader>();
        structure.Setup(s => s.GetVirtualFolders()).Returns([new VirtualFolderInfo { ItemId = _library.ToString("N") }]);
        var lifetime = new Mock<IHostApplicationLifetime>();
        lifetime.Setup(l => l.ApplicationStopping).Returns(CancellationToken.None);

        return new AdoptionService(
            _factory.Object,
            Mock.Of<IHttpClientFactory>(),
            library.Object,
            users.Object,
            _userData.Object,
            structure.Object,
            Mock.Of<IApplicationPaths>(),
            _logger,
            TimeProvider.System,
            lifetime.Object);
    }

    private TesserafinDbContext CreateDbContext() => CreateDbContext(_dbOptions);

    private static TesserafinDbContext CreateDbContext(DbContextOptions<TesserafinDbContext> options)
        => new(
            options,
            NullLogger<TesserafinDbContext>.Instance,
            new SqliteDatabaseProvider(null!, NullLogger<SqliteDatabaseProvider>.Instance));

    private sealed class AfterFirstRead(Action action) : DbCommandInterceptor
    {
        private Action? _action = action;

        public override InterceptionResult DataReaderDisposing(DbCommand command, DataReaderDisposingEventData eventData, InterceptionResult result)
        {
            Interlocked.Exchange(ref _action, null)?.Invoke();
            return result;
        }
    }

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
