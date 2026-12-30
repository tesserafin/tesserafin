using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Tesserafin.Common;
using Tesserafin.Common.Net;
using Tesserafin.Controller;
using Tesserafin.Controller.Drawing;
using Tesserafin.Controller.Events;
using Tesserafin.Data;
using Tesserafin.Data.Enums;
using Tesserafin.Database.Implementations;
using Tesserafin.Database.Providers.Sqlite;
using Tesserafin.Model.Cryptography;
using Tesserafin.Server.Core.Cryptography;
using Tesserafin.Server.Implementations.Users;
using Xunit;

namespace Tesserafin.Server.Implementations.Tests.Users
{
    public sealed class UserManagerLockoutTests : IDisposable
    {
        private readonly SqliteConnection _connection;
        private readonly DbContextOptions<TesserafinDbContext> _dbOptions;
        private readonly UserPasswords _passwords = new(new CryptographyProvider());
        private readonly UserManager _userManager;

        public UserManagerLockoutTests()
        {
            _connection = new SqliteConnection("Data Source=:memory:");
            _connection.Open();

            _dbOptions = new DbContextOptionsBuilder<TesserafinDbContext>()
                .UseSqlite(_connection)
                .Options;

            // Create the schema
            using var ctx = CreateDbContext();
            ctx.Database.EnsureCreated();

            var factory = new Mock<IDbContextFactory<TesserafinDbContext>>();
            factory.Setup(f => f.CreateDbContext()).Returns(CreateDbContext);
            factory.Setup(f => f.CreateDbContextAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync(CreateDbContext);

            var appPaths = new Mock<IServerApplicationPaths>();
            appPaths.Setup(x => x.ProgramDataPath).Returns(Path.GetTempPath());

            var appHost = new Mock<IApplicationHost>();

            _userManager = new UserManager(
                factory.Object,
                new NoopEventManager(),
                LocalNetwork(),
                appHost.Object,
                new Mock<IImageProcessor>().Object,
                NullLogger<UserManager>.Instance,
                _passwords,
                new PasswordResetPins(appPaths.Object));
        }

        public void Dispose()
        {
            _userManager.Dispose();
            _connection.Dispose();
        }

        private TesserafinDbContext CreateDbContext()
        {
            return new TesserafinDbContext(
                _dbOptions,
                NullLogger<TesserafinDbContext>.Instance,
                new SqliteDatabaseProvider(null!, NullLogger<SqliteDatabaseProvider>.Instance));
        }

        [Fact]
        public async Task AuthenticateUser_ReachingTheAttemptLimit_PersistsTheLockout()
        {
            var user = await _userManager.CreateUserAsync("lockout-target");
            var policy = _userManager.GetUserDto(user).Policy;
            policy!.LoginAttemptsBeforeLockout = 3;
            await _userManager.UpdatePolicyAsync(user.Id, policy);

            for (var attempt = 0; attempt < 3; attempt++)
            {
                Assert.Null(await _userManager.AuthenticateUser("lockout-target", "wrong", "192.168.1.10", true));
            }

            var stored = _userManager.GetUserById(user.Id);
            Assert.NotNull(stored);
            Assert.Equal(3, stored.InvalidLoginAttemptCount);
            Assert.True(stored.HasPermission(PermissionKind.IsDisabled));
        }

        [Fact]
        public async Task SignIn_ReplacesAHashMadeInAnOlderWay()
        {
            const string Password = "a long password";
            var user = await _userManager.CreateUserAsync("old-hash");
            var salt = new byte[16];
            var old = new PasswordHash("PBKDF2", Rfc2898DeriveBytes.Pbkdf2(Password, salt, 1000, HashAlgorithmName.SHA1, 32), salt, new Dictionary<string, string> { ["iterations"] = "1000" }).ToString();
            await using (var context = CreateDbContext())
            {
                await context.Users.ExecuteUpdateAsync(e => e.SetProperty(u => u.Password, old), TestContext.Current.CancellationToken);
            }

            Assert.Null(await _userManager.AuthenticateUser("old-hash", "wrong", "192.168.1.10", true));
            Assert.Equal(old, _userManager.GetUserById(user.Id)!.Password);

            Assert.NotNull(await _userManager.AuthenticateUser("old-hash", Password, "192.168.1.10", true));
            var stored = _userManager.GetUserById(user.Id)!;
            Assert.False(_passwords.IsOutdated(stored));
            Assert.NotNull(await _userManager.AuthenticateUser("old-hash", Password, "192.168.1.10", true));
        }

        [Fact]
        public async Task SavingAPolicyAsItWasRead_ChangesNothing()
        {
            var user = await _userManager.CreateUserAsync("same");
            var policy = _userManager.GetUserDto(user).Policy!;
            policy.EnableLyricManagement = true;
            policy.EnableContentPackManagement = true;
            await _userManager.UpdatePolicyAsync(user.Id, policy);

            var read = _userManager.GetUserDto(_userManager.GetUserById(user.Id)!).Policy!;
            await _userManager.UpdatePolicyAsync(user.Id, read);

            var stored = _userManager.GetUserDto(_userManager.GetUserById(user.Id)!).Policy!;
            Assert.True(stored.EnableLyricManagement);
            Assert.Equivalent(policy, stored, strict: true);
        }

        private static INetworkManager LocalNetwork()
        {
            var networkManager = new Mock<INetworkManager>();
            networkManager.Setup(x => x.IsInLocalNetwork(It.IsAny<string>())).Returns(true);
            return networkManager.Object;
        }

        private sealed class NoopEventManager : IEventManager
        {
            public void Publish<T>(T eventArgs)
                where T : EventArgs
            {
            }

            public Task PublishAsync<T>(T eventArgs)
                where T : EventArgs
                => Task.CompletedTask;
        }
    }
}
