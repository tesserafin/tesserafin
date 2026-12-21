using System;
using System.Linq;
using System.Threading.Tasks;
using AutoFixture;
using AutoFixture.AutoMoq;
using Moq;
using Tesserafin.Common.Extensions;
using Tesserafin.Controller.Authentication;
using Tesserafin.Controller.Configuration;
using Tesserafin.Controller.Net;
using Tesserafin.Model.Configuration;
using Tesserafin.Server.Core.QuickConnect;
using Xunit;

namespace Tesserafin.Server.Implementations.Tests.QuickConnect
{
    public class QuickConnectManagerTests
    {
        private static readonly AuthorizationInfo _quickConnectAuthInfo = new AuthorizationInfo
        {
            Device = "Device",
            DeviceId = "DeviceId",
            Client = "Client",
            Version = "1.0.0"
        };

        private readonly Fixture _fixture;
        private readonly ServerConfiguration _config;
        private readonly QuickConnectManager _quickConnectManager;

        public QuickConnectManagerTests()
        {
            _config = new ServerConfiguration();
            var configManager = new Mock<IServerConfigurationManager>();
            configManager.Setup(x => x.Configuration).Returns(_config);

            _fixture = new Fixture();
            _fixture.Customize(new AutoMoqCustomization
            {
                ConfigureMembers = true
            }).Inject(configManager.Object);

            // User object contains circular references.
            _fixture.Behaviors.OfType<ThrowingRecursionBehavior>().ToList()
                .ForEach(b => _fixture.Behaviors.Remove(b));
            _fixture.Behaviors.Add(new OmitOnRecursionBehavior());

            _quickConnectManager = _fixture.Create<QuickConnectManager>();
        }

        [Fact]
        public void IsEnabled_QuickConnectUnavailable_False()
        {
            _config.QuickConnectAvailable = false;
            Assert.False(_quickConnectManager.IsEnabled);
        }

        [Theory]
        [InlineData("", "DeviceId", "Client", "1.0.0")]
        [InlineData("Device", "", "Client", "1.0.0")]
        [InlineData("Device", "DeviceId", "", "1.0.0")]
        [InlineData("Device", "DeviceId", "Client", "")]
        public void TryConnect_InvalidAuthorizationInfo_ThrowsArgumentException(string device, string deviceId, string client, string version)
            => Assert.Throws<ArgumentException>(() => _quickConnectManager.TryConnect(
                new AuthorizationInfo
                {
                    Device = device,
                    DeviceId = deviceId,
                    Client = client,
                    Version = version
                }));

        [Fact]
        public void TryConnect_QuickConnectUnavailable_ThrowsAuthenticationException()
        {
            _config.QuickConnectAvailable = false;
            Assert.Throws<AuthenticationException>(() => _quickConnectManager.TryConnect(_quickConnectAuthInfo));
        }

        [Fact]
        public void CheckRequestStatus_QuickConnectUnavailable_ThrowsAuthenticationException()
        {
            _config.QuickConnectAvailable = false;
            Assert.Throws<AuthenticationException>(() => _quickConnectManager.CheckRequestStatus(string.Empty));
        }

        [Fact]
        public async Task AuthorizeRequest_QuickConnectUnavailable_ThrowsAuthenticationException()
        {
            _config.QuickConnectAvailable = false;
            await Assert.ThrowsAsync<AuthenticationException>(() => _quickConnectManager.AuthorizeRequest(Guid.Empty, string.Empty));
        }

        [Fact]
        public void GetAuthorizedRequest_QuickConnectUnavailable_ThrowsAuthenticationException()
        {
            _config.QuickConnectAvailable = false;
            Assert.Throws<AuthenticationException>(() => _quickConnectManager.GetAuthorizedRequest(string.Empty));
        }

        [Fact]
        public void IsEnabled_QuickConnectAvailable_True()
        {
            _config.QuickConnectAvailable = true;
            Assert.True(_quickConnectManager.IsEnabled);
        }

        [Fact]
        public void CheckRequestStatus_QuickConnectAvailable_Success()
        {
            _config.QuickConnectAvailable = true;
            var res1 = _quickConnectManager.TryConnect(_quickConnectAuthInfo);
            var res2 = _quickConnectManager.CheckRequestStatus(res1.Secret);
            Assert.Equal(res1, res2);
        }

        [Fact]
        public void CheckRequestStatus_UnknownSecret_ThrowsResourceNotFoundException()
        {
            _config.QuickConnectAvailable = true;
            Assert.Throws<ResourceNotFoundException>(() => _quickConnectManager.CheckRequestStatus("Unknown secret"));
        }

        [Fact]
        public void GetAuthorizedRequest_UnknownSecret_ThrowsResourceNotFoundException()
        {
            _config.QuickConnectAvailable = true;
            Assert.Throws<ResourceNotFoundException>(() => _quickConnectManager.GetAuthorizedRequest("Unknown secret"));
        }

        [Fact]
        public async Task AuthorizeRequest_QuickConnectAvailable_Success()
        {
            _config.QuickConnectAvailable = true;
            var res = _quickConnectManager.TryConnect(_quickConnectAuthInfo);
            Assert.True(await _quickConnectManager.AuthorizeRequest(Guid.Empty, res.Code));
        }

        [Fact]
        public void GetPendingRequest_QuickConnectUnavailable_ThrowsAuthenticationException()
        {
            _config.QuickConnectAvailable = false;
            Assert.Throws<AuthenticationException>(() => _quickConnectManager.GetPendingRequest(string.Empty));
        }

        [Fact]
        public void GetPendingRequest_UnknownCode_ThrowsResourceNotFoundException()
        {
            _config.QuickConnectAvailable = true;
            Assert.Throws<ResourceNotFoundException>(() => _quickConnectManager.GetPendingRequest("000000"));
        }

        [Fact]
        public void GetPendingRequest_PendingCode_ReturnsTheRequestingDeviceWithoutItsSecret()
        {
            _config.QuickConnectAvailable = true;
            var res = _quickConnectManager.TryConnect(_quickConnectAuthInfo);

            var pending = _quickConnectManager.GetPendingRequest(res.Code);

            Assert.Equal("Device", pending.DeviceName);
            Assert.Equal("Client", pending.AppName);
            Assert.Equal("1.0.0", pending.AppVersion);
            Assert.Equal(res.DateAdded, pending.DateAdded);
            Assert.Equal(res.DateAdded.AddMinutes(10), pending.ExpiresAt);
            Assert.DoesNotContain(
                typeof(Tesserafin.Model.QuickConnect.QuickConnectPendingRequest).GetProperties(),
                property => property.Name is "Secret" or "Code" or "DeviceId");
        }

        [Fact]
        public async Task GetPendingRequest_AuthorizedCode_ThrowsResourceNotFoundException()
        {
            _config.QuickConnectAvailable = true;
            var res = _quickConnectManager.TryConnect(_quickConnectAuthInfo);
            await _quickConnectManager.AuthorizeRequest(Guid.Empty, res.Code);

            Assert.Throws<ResourceNotFoundException>(() => _quickConnectManager.GetPendingRequest(res.Code));
        }
    }
}
