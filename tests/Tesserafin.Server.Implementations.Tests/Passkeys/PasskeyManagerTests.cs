using System;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Tesserafin.Common.Extensions;
using Tesserafin.Controller;
using Tesserafin.Controller.Configuration;
using Tesserafin.Controller.Library;
using Tesserafin.Data.Entities;
using Tesserafin.Database.Implementations;
using Tesserafin.Database.Implementations.Locking;
using Tesserafin.Database.Providers.Sqlite;
using Tesserafin.Model.Configuration;
using Tesserafin.Server.Core.Passkeys;
using Tesserafin.Server.Integration.Tests;
using Xunit;

namespace Tesserafin.Server.Implementations.Tests.Passkeys;

public sealed class PasskeyManagerTests : IDisposable
{
    private const string Origin = "https://media.example.org";
    private static readonly Guid _iCloudKeychain = new("fbfc3007-154e-4ecc-8c0b-6e020557d7bd");

    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly User _alice = new("alice", "auth", "reset");
    private readonly User _bob = new("bob", "auth", "reset");
    private readonly ServerConfiguration _config = new() { PasskeysEnabled = true, PasskeyRelyingPartyId = "media.example.org" };
    private readonly ManualTime _time = new();
    private readonly IDbContextFactory<TesserafinDbContext> _factory;
    private readonly PasskeyManager _manager;
    private readonly SoftwareAuthenticator _phone = new(_iCloudKeychain);

    public PasskeyManagerTests()
    {
        _connection.Open();
        var options = new DbContextOptionsBuilder<TesserafinDbContext>()
            .UseSqlite(_connection, o => o.MigrationsAssembly(typeof(SqliteDatabaseProvider).Assembly))
            .Options;
        TesserafinDbContext Create() => new(
            options,
            NullLogger<TesserafinDbContext>.Instance,
            new SqliteDatabaseProvider(null!, NullLogger<SqliteDatabaseProvider>.Instance),
            new NoLockBehavior(NullLogger<NoLockBehavior>.Instance));
        var factory = new Mock<IDbContextFactory<TesserafinDbContext>>();
        factory.Setup(f => f.CreateDbContext()).Returns(Create);
        factory.Setup(f => f.CreateDbContextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Create);
        _factory = factory.Object;
        using (var db = _factory.CreateDbContext())
        {
            db.Database.Migrate();
            db.Users.AddRange(_alice, _bob);
            db.SaveChanges();
        }

        var configuration = new Mock<IServerConfigurationManager>();
        configuration.SetupGet(c => c.Configuration).Returns(_config);
        var host = new Mock<IServerApplicationHost>();
        host.SetupGet(h => h.FriendlyName).Returns("Living room server");
        var users = new Mock<IUserManager>();
        users.Setup(u => u.GetUserById(_alice.Id)).Returns(_alice);
        users.Setup(u => u.GetUserById(_bob.Id)).Returns(_bob);
        _manager = new PasskeyManager(_factory, configuration.Object, host.Object, users.Object, new PasskeyCeremonyStore(_time), _time, NullLogger<PasskeyManager>.Instance);
    }

    public void Dispose()
    {
        _phone.Dispose();
        _connection.Dispose();
    }

    [Fact]
    public async Task RegistersADiscoverableUserVerifiedPasskeyAndListsItWithoutSecrets()
    {
        var ceremony = _manager.BeginRegistration(_alice.Id);
        var options = ceremony.Options;
        Assert.Equal("media.example.org", options.GetProperty("rp").GetProperty("id").GetString());
        Assert.Equal("Living room server", options.GetProperty("rp").GetProperty("name").GetString());
        Assert.Equal("alice", options.GetProperty("user").GetProperty("name").GetString());
        Assert.Equal(32, SoftwareAuthenticator.FromBase64Url(options.GetProperty("user").GetProperty("id").GetString()!).Length);
        Assert.NotEqual(_alice.Id.ToByteArray(), SoftwareAuthenticator.FromBase64Url(options.GetProperty("user").GetProperty("id").GetString()!));
        Assert.Equal("required", options.GetProperty("authenticatorSelection").GetProperty("residentKey").GetString());
        Assert.Equal("required", options.GetProperty("authenticatorSelection").GetProperty("userVerification").GetString());
        Assert.Equal("none", options.GetProperty("attestation").GetString());

        var dto = await _manager.CompleteRegistrationAsync(_alice.Id, ceremony.CeremonyId, _phone.Create(options, Origin), null, "Alice's phone", CancellationToken.None);

        Assert.Equal("iCloud Keychain", dto.Name);
        Assert.Equal("iCloud Keychain", dto.Model);
        Assert.True(dto.IsSynced);
        Assert.Equal(_time.GetUtcNow().UtcDateTime, dto.CreatedAt);
        Assert.Equal(dto, Assert.Single(_manager.GetPasskeys(_alice.Id)));
        Assert.Empty(_manager.GetPasskeys(_bob.Id));

        using var db = _factory.CreateDbContext();
        var stored = Assert.Single(db.PasskeyCredentials);
        Assert.Equal(_phone.CredentialId.ToArray(), stored.CredentialId);
        Assert.Equal("Internal,Hybrid", stored.Transports, ignoreCase: true);
    }

    [Fact]
    public async Task ASecondPasskeyExcludesTheFirstAndSharesItsUserHandle()
    {
        await Register(_alice, _phone);
        var ceremony = _manager.BeginRegistration(_alice.Id);
        var excluded = ceremony.Options.GetProperty("excludeCredentials").EnumerateArray().Select(e => e.GetProperty("id").GetString()).ToList();
        Assert.Equal([SoftwareAuthenticator.Base64Url(_phone.CredentialId.ToArray())], excluded);

        using var key = new SoftwareAuthenticator(Guid.Empty) { Flags = SoftwareAuthenticator.FlagUserPresent | SoftwareAuthenticator.FlagUserVerified };
        var dto = await _manager.CompleteRegistrationAsync(_alice.Id, ceremony.CeremonyId, key.Create(ceremony.Options, Origin), "  Blue key  ", "Laptop", CancellationToken.None);
        Assert.Equal("Blue key", dto.Name);
        Assert.Null(dto.Model);
        Assert.False(dto.IsSynced);

        using var db = _factory.CreateDbContext();
        Assert.Single(db.PasskeyCredentials.Select(p => p.UserHandle).AsEnumerable().Distinct(new BytesComparer()));
    }

    [Fact]
    public async Task ACeremonyIsSingleUseOwnedAndShortLived()
    {
        var ceremony = _manager.BeginRegistration(_alice.Id);
        var answer = _phone.Create(ceremony.Options, Origin);
        await Assert.ThrowsAsync<ArgumentException>(() => _manager.CompleteRegistrationAsync(_bob.Id, ceremony.CeremonyId, answer, null, null, CancellationToken.None));
        // Bob's attempt consumed it: Alice cannot reuse it either.
        await Assert.ThrowsAsync<ArgumentException>(() => _manager.CompleteRegistrationAsync(_alice.Id, ceremony.CeremonyId, answer, null, null, CancellationToken.None));

        var late = _manager.BeginRegistration(_alice.Id);
        _time.Advance(PasskeyCeremonyStore.Lifetime);
        await Assert.ThrowsAsync<ArgumentException>(() => _manager.CompleteRegistrationAsync(_alice.Id, late.CeremonyId, _phone.Create(late.Options, Origin), null, null, CancellationToken.None));

        var used = _manager.BeginRegistration(_alice.Id);
        await _manager.CompleteRegistrationAsync(_alice.Id, used.CeremonyId, _phone.Create(used.Options, Origin), null, null, CancellationToken.None);
        using var other = new SoftwareAuthenticator(Guid.Empty);
        await Assert.ThrowsAsync<ArgumentException>(() => _manager.CompleteRegistrationAsync(_alice.Id, used.CeremonyId, other.Create(used.Options, Origin), null, null, CancellationToken.None));
        Assert.Single(_manager.GetPasskeys(_alice.Id));
    }

    [Theory]
    [InlineData("https://evil.example", null)]
    [InlineData("http://media.example.org", null)]
    [InlineData(Origin, "evil.example")]
    public async Task RefusesAnAnswerFromAnotherOriginOrForAnotherDomain(string origin, string? rpId)
    {
        var ceremony = _manager.BeginRegistration(_alice.Id);
        await Assert.ThrowsAsync<ArgumentException>(() => _manager.CompleteRegistrationAsync(_alice.Id, ceremony.CeremonyId, _phone.Create(ceremony.Options, origin, rpId), null, null, CancellationToken.None));
        Assert.Empty(_manager.GetPasskeys(_alice.Id));
    }

    [Fact]
    public async Task RefusesAPasskeyThatDidNotVerifyThePerson()
    {
        _phone.Flags = SoftwareAuthenticator.FlagUserPresent;
        var ceremony = _manager.BeginRegistration(_alice.Id);
        await Assert.ThrowsAsync<ArgumentException>(() => _manager.CompleteRegistrationAsync(_alice.Id, ceremony.CeremonyId, _phone.Create(ceremony.Options, Origin), null, null, CancellationToken.None));
    }

    [Fact]
    public async Task RefusesACredentialIdAlreadyRegistered()
    {
        await Register(_alice, _phone);
        var ceremony = _manager.BeginRegistration(_bob.Id);
        await Assert.ThrowsAsync<ArgumentException>(() => _manager.CompleteRegistrationAsync(_bob.Id, ceremony.CeremonyId, _phone.Create(ceremony.Options, Origin), null, null, CancellationToken.None));
        Assert.Empty(_manager.GetPasskeys(_bob.Id));
    }

    [Fact]
    public async Task OffMeansNoRegistrationButStoredPasskeysCanStillBeRemoved()
    {
        await Register(_alice, _phone);
        _config.PasskeysEnabled = false;
        Assert.False(_manager.IsActive);
        Assert.Throws<ResourceNotFoundException>(() => _manager.BeginRegistration(_alice.Id));

        var passkey = Assert.Single(_manager.GetPasskeys(_alice.Id));
        _manager.Delete(_alice.Id, passkey.Id);
        Assert.Empty(_manager.GetPasskeys(_alice.Id));
    }

    [Fact]
    public async Task RenameAndDeleteOnlyReachTheOwnersPasskeys()
    {
        var passkey = await Register(_alice, _phone);
        Assert.Throws<ResourceNotFoundException>(() => _manager.Rename(_bob.Id, passkey.Id, "Mine now"));
        Assert.Throws<ResourceNotFoundException>(() => _manager.Delete(_bob.Id, passkey.Id));
        Assert.Throws<ArgumentException>(() => _manager.Rename(_alice.Id, passkey.Id, "   "));

        Assert.Equal(new string('x', 64), _manager.Rename(_alice.Id, passkey.Id, new string('x', 80)).Name);
        Assert.Equal("Work laptop", _manager.Rename(_alice.Id, passkey.Id, " Work laptop ").Name);
        Assert.Equal("Work laptop", Assert.Single(_manager.GetPasskeys(_alice.Id)).Name);
    }

    [Fact]
    public async Task RevokeAllAndDeletingThePersonRemoveEveryPasskey()
    {
        await Register(_alice, _phone);
        using var key = new SoftwareAuthenticator(Guid.Empty);
        await Register(_alice, key);
        using var bobs = new SoftwareAuthenticator(Guid.Empty);
        await Register(_bob, bobs);

        Assert.Equal(2, _manager.DeleteAll(_alice.Id));
        Assert.Empty(_manager.GetPasskeys(_alice.Id));

        await using var db = _factory.CreateDbContext();
        db.Users.Remove(db.Users.Single(u => u.Id.Equals(_bob.Id)));
        await db.SaveChangesAsync(CancellationToken.None);
        Assert.Empty(db.PasskeyCredentials);
    }

    [Fact]
    public void PendingCeremoniesAreBoundedPerPersonAndInTotal()
    {
        var store = new PasskeyCeremonyStore(_time);
        var first = store.Add(_alice.Id, "first");
        var others = Enumerable.Range(0, PasskeyCeremonyStore.MaxPerOwner).Select(i =>
        {
            _time.Advance(TimeSpan.FromSeconds(1));
            return store.Add(_alice.Id, i);
        }).ToList();
        var bobs = store.Add(_bob.Id, "bob");

        Assert.Null(store.Take(first, _alice.Id));
        Assert.Equal(PasskeyCeremonyStore.MaxPerOwner - 1, store.Take(others[^1], _alice.Id));
        Assert.Equal("bob", store.Take(bobs, _bob.Id));

        for (var i = 0; i < PasskeyCeremonyStore.MaxTotal + 10; i++)
        {
            store.Add(Guid.NewGuid(), i);
        }

        Assert.Equal(PasskeyCeremonyStore.MaxTotal, store.Count);
    }

    private async Task<Model.Passkeys.PasskeyDto> Register(User user, SoftwareAuthenticator authenticator)
    {
        var ceremony = _manager.BeginRegistration(user.Id);
        return await _manager.CompleteRegistrationAsync(user.Id, ceremony.CeremonyId, authenticator.Create(ceremony.Options, Origin), null, null, CancellationToken.None);
    }

    private sealed class ManualTime : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }

    private sealed class BytesComparer : System.Collections.Generic.IEqualityComparer<byte[]>
    {
        public bool Equals(byte[]? x, byte[]? y) => x.AsSpan().SequenceEqual(y);

        public int GetHashCode(byte[] obj) => obj.Length;
    }
}
