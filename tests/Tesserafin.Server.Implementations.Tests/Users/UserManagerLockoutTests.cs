using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Tesserafin.Common;
using Tesserafin.Common.Net;
using Tesserafin.Controller;
using Tesserafin.Controller.Authentication;
using Tesserafin.Controller.Configuration;
using Tesserafin.Controller.Drawing;
using Tesserafin.Controller.Events;
using Tesserafin.Controller.Library;
using Tesserafin.Data;
using Tesserafin.Data.Enums;
using Tesserafin.Database.Implementations;
using Tesserafin.Database.Implementations.Locking;
using Tesserafin.Database.Providers.Sqlite;
using Tesserafin.Model.Configuration;
using Tesserafin.Model.Cryptography;
using Tesserafin.Model.Users;
using Tesserafin.Server.Implementations.Users;
using Xunit;

namespace Tesserafin.Server.Implementations.Tests.Users
{
    public sealed class UserManagerLockoutTests : IDisposable
    {
        private readonly SqliteConnection _connection;
        private readonly DbContextOptions<TesserafinDbContext> _dbOptions;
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

            var cryptoProvider = new Mock<ICryptoProvider>();
            var configManager = new Mock<IServerConfigurationManager>();
            var appPaths = new Mock<IServerApplicationPaths>();
            appPaths.Setup(x => x.ProgramDataPath).Returns(Path.GetTempPath());
            configManager.Setup(x => x.ApplicationPaths).Returns(appPaths.Object);
            configManager.Setup(x => x.Configuration).Returns(new ServerConfiguration());

            var appHost = new Mock<IApplicationHost>();

            var defaultAuthProvider = new DefaultAuthenticationProvider(
                NullLogger<DefaultAuthenticationProvider>.Instance,
                cryptoProvider.Object);
            var invalidAuthProvider = new InvalidAuthProvider();
            var defaultPasswordResetProvider = new DefaultPasswordResetProvider(
                configManager.Object,
                appHost.Object);

            _userManager = new UserManager(
                factory.Object,
                new NoopEventManager(),
                LocalNetwork(),
                appHost.Object,
                new Mock<IImageProcessor>().Object,
                NullLogger<UserManager>.Instance,
                configManager.Object,
                new IPasswordResetProvider[] { defaultPasswordResetProvider },
                new IAuthenticationProvider[] { defaultAuthProvider, invalidAuthProvider });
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
                new SqliteDatabaseProvider(null!, NullLogger<SqliteDatabaseProvider>.Instance),
                new NoLockBehavior(NullLogger<NoLockBehavior>.Instance));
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
