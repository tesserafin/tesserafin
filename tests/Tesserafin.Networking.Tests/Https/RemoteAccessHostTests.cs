using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Tesserafin.Common.Configuration;
using Tesserafin.Common.Net;
using Tesserafin.Model.Net;
using Tesserafin.Networking.Https;
using Xunit;
using IConfigurationManager = Tesserafin.Common.Configuration.IConfigurationManager;

namespace Tesserafin.Networking.Tests.Https;

public sealed class RemoteAccessHostTests : IAsyncLifetime
{
    private readonly Clock _clock = new();
    private readonly ServerCertificates _certificates = new();
    private readonly Mock<INetworkManager> _network = new();
    private readonly NetworkConfiguration _settings = new() { EnableRemoteAccess = true, Domain = "media.example.org" };
    private readonly string _folder = Directory.CreateTempSubdirectory("tesserafin-https-").FullName;
    private readonly FakeCertificateAuthority _authority;
    private readonly RemoteAccessHost _host;
    private WebApplication? _server;

    public RemoteAccessHostTests()
    {
        _authority = new FakeCertificateAuthority(_clock);
        _host = CreateHost();
    }

    public async ValueTask InitializeAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseKestrelHttpsConfiguration();
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0, listen => listen.UseHttps(_certificates.Configure)));
        _server = builder.Build();
        await _server.StartAsync(TestContext.Current.CancellationToken);
        _authority.ServerPort = new Uri(_server.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single()).Port;
    }

    public async ValueTask DisposeAsync()
    {
        if (_server is not null)
        {
            await _server.DisposeAsync();
        }

        _host.Dispose();
        _authority.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public async Task Update_AccessIsOff_ShowsNothingAndAsksNobody()
    {
        _settings.EnableRemoteAccess = false;

        await UpdateAsync();

        Assert.Equal(RemoteAccessState.Off, _host.GetInfo().State);
        Assert.Empty(_authority.Orders);
        Assert.Null(await _authority.ConnectAsync());
    }

    [Fact]
    public async Task Update_Domain_GetsACertificateForIt()
    {
        _settings.BaseUrl = "/media";
        _authority.ForgetsNonce = true;

        await UpdateAsync();

        var info = _host.GetInfo();
        Assert.Equal(RemoteAccessState.Ready, info.State);
        Assert.Null(info.Problem);
        Assert.Equal("https://media.example.org/media", info.Address);
        Assert.Equal(8920, info.Port);
        Assert.Equal(_clock.GetUtcNow().AddDays(90).UtcDateTime, info.Expires!.Value, TimeSpan.FromSeconds(2));
        Assert.Equal(["dns media.example.org -"], _authority.Orders);

        // A visitor that arrives during the proof does not see it.
        Assert.Null(_authority.SeenByVisitor);
        await AssertTrustedAsync("media.example.org");
    }

    [Fact]
    public async Task Update_DomainWithAccents_OrdersItsAsciiForm()
    {
        _settings.Domain = "médiathèque.example.org";

        await UpdateAsync();

        Assert.Equal(["dns xn--mdiathque-53af.example.org -"], _authority.Orders);
        Assert.Equal(RemoteAccessState.Ready, _host.GetInfo().State);
    }

    [Fact]
    public async Task Update_NoDomain_GetsAShortCertificateForTheAddress()
    {
        _settings.Domain = string.Empty;
        _authority.Life = TimeSpan.FromDays(6);

        await UpdateAsync();

        Assert.Equal(["ip 203.0.113.5 shortlived"], _authority.Orders);
        Assert.Equal("https://203.0.113.5", _host.GetInfo().Address);
        await AssertTrustedAsync("203.0.113.5");

        // The provider gave another address to the home.
        _authority.PublicAddress = "203.0.113.6";
        await UpdateAsync();

        Assert.Equal("https://203.0.113.6", _host.GetInfo().Address);
        await AssertTrustedAsync("203.0.113.6");
    }

    [Fact]
    public async Task Update_NobodyTellsTheAddress_KeepsTheCertificate()
    {
        _settings.Domain = string.Empty;
        _authority.Life = TimeSpan.FromDays(6);
        await UpdateAsync();

        _authority.PublicAddress = null;
        await UpdateAsync();

        Assert.Equal(RemoteAccessState.Ready, _host.GetInfo().State);
        Assert.Equal("https://203.0.113.5", _host.GetInfo().Address);
        Assert.Single(_authority.Orders);
        await AssertTrustedAsync("203.0.113.5");
    }

    [Fact]
    public async Task Update_NobodyTellsTheAddressOfANewServer_SaysSo()
    {
        _settings.Domain = string.Empty;
        _authority.PublicAddress = null;

        await UpdateAsync();

        Assert.Equal(RemoteAccessProblem.NoPublicAddress, _host.GetInfo().Problem);
        Assert.Empty(_authority.Orders);
    }

    [Fact]
    public async Task Update_AddressOfTheServerIsPublic_UsesIt()
    {
        _settings.Domain = string.Empty;
        _network.Setup(x => x.GetPublicAddress()).Returns(IPAddress.Parse("198.51.100.9"));

        await UpdateAsync();

        Assert.Equal(["ip 198.51.100.9 shortlived"], _authority.Orders);
    }

    [Fact]
    public async Task Update_RestartedServer_KeepsItsCertificate()
    {
        await UpdateAsync();
        _certificates.Use(null);

        using var restarted = CreateHost();
        await restarted.UpdateAsync(TestContext.Current.CancellationToken);

        Assert.Equal(RemoteAccessState.Ready, restarted.GetInfo().State);
        Assert.Single(_authority.Orders);
        await AssertTrustedAsync("media.example.org");
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(Path.Join(_folder, "https")));
        }
    }

    [Fact]
    public async Task Update_LastThirdOfTheCertificate_RenewsIt()
    {
        await UpdateAsync();
        var first = _host.GetInfo().Expires;

        _clock.Advance(TimeSpan.FromDays(59));
        await UpdateAsync();
        Assert.Single(_authority.Orders);

        _clock.Advance(TimeSpan.FromDays(2));
        _authority.Refusal = "connection";
        await UpdateAsync();

        // The certificate still serves until it expires.
        Assert.Equal(RemoteAccessState.Ready, _host.GetInfo().State);
        Assert.Equal(RemoteAccessProblem.Unreachable, _host.GetInfo().Problem);
        Assert.Equal(first, _host.GetInfo().Expires);
        Assert.NotNull(await _authority.ConnectAsync());

        _authority.Refusal = null;
        _clock.Advance(TimeSpan.FromMinutes(15));
        await UpdateAsync();

        Assert.Equal(3, _authority.Orders.Count);
        Assert.Null(_host.GetInfo().Problem);
        Assert.True(_host.GetInfo().Expires > first);
    }

    [Theory]
    [InlineData("connection", RemoteAccessProblem.Unreachable)]
    [InlineData("unauthorized", RemoteAccessProblem.AnotherServerAnswers)]
    [InlineData("tls", RemoteAccessProblem.AnotherServerAnswers)]
    [InlineData("dns", RemoteAccessProblem.DomainNotFound)]
    [InlineData("caa", RemoteAccessProblem.Refused)]
    [InlineData("rateLimited", RemoteAccessProblem.TooManyAttempts)]
    [InlineData("serverInternal", RemoteAccessProblem.AuthorityUnavailable)]
    public async Task Update_Refused_SaysWhy(string error, RemoteAccessProblem expected)
    {
        _authority.Refusal = error;

        await UpdateAsync();

        var info = _host.GetInfo();
        Assert.Equal(RemoteAccessState.Failed, info.State);
        Assert.Equal(expected, info.Problem);
        Assert.Equal("Details about " + error, info.Detail);
        Assert.Null(info.Address);
        Assert.Equal(_clock.GetUtcNow().AddMinutes(15).UtcDateTime, info.NextAttempt);
        Assert.Null(await _authority.ConnectAsync());
    }

    [Fact]
    public async Task Update_AfterAFailure_WaitsLongerEachTimeUnlessAsked()
    {
        _authority.Refusal = "connection";
        await UpdateAsync();

        Assert.Equal(TimeSpan.FromMinutes(15), await UpdateAsync());
        Assert.Single(_authority.Orders);

        _clock.Advance(TimeSpan.FromMinutes(15));
        Assert.Equal(TimeSpan.FromMinutes(30), await UpdateAsync());
        Assert.Equal(2, _authority.Orders.Count);

        _authority.Refusal = null;
        _host.Retry();
        Assert.Equal(RemoteAccessState.Preparing, _host.GetInfo().State);
        await UpdateAsync();

        Assert.Equal(RemoteAccessState.Ready, _host.GetInfo().State);
    }

    [Fact]
    public async Task Update_AuthorityAsksToWait_WaitsEvenIfAsked()
    {
        _authority.RetryAfter = TimeSpan.FromHours(2);
        await UpdateAsync();

        _host.Retry();
        Assert.Equal(TimeSpan.FromHours(1), await UpdateAsync());

        var info = _host.GetInfo();
        Assert.Empty(_authority.Orders);
        Assert.Equal(RemoteAccessProblem.TooManyAttempts, info.Problem);
        Assert.Equal(_clock.GetUtcNow().AddHours(2).UtcDateTime, info.NextAttempt);

        _authority.RetryAfter = null;
        _clock.Advance(TimeSpan.FromHours(2));
        await UpdateAsync();

        Assert.Equal(RemoteAccessState.Ready, _host.GetInfo().State);
    }

    [Fact]
    public async Task Update_AnotherProgramHasThePort_AsksNobody()
    {
        _certificates.IsPortInUse = true;

        await UpdateAsync();

        Assert.Equal(RemoteAccessProblem.PortInUse, _host.GetInfo().Problem);
        Assert.Empty(_authority.Orders);
    }

    [Fact]
    public async Task Update_ReverseProxy_LeavesTheCertificateToIt()
    {
        _settings.KnownProxies = ["192.168.1.2"];

        await UpdateAsync();

        Assert.Equal(RemoteAccessState.ReverseProxy, _host.GetInfo().State);
        Assert.Empty(_authority.Orders);
    }

    [Fact]
    public async Task Update_OwnCertificate_ShowsIt()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var own = new CertificateRequest("CN=own.example.org", key, HashAlgorithmName.SHA256)
            .CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        _settings.CertificatePath = Path.Join(_folder, "own.pfx");
        await File.WriteAllBytesAsync(_settings.CertificatePath, own.Export(X509ContentType.Pkcs12), TestContext.Current.CancellationToken);

        await UpdateAsync();

        Assert.Equal(RemoteAccessState.OwnCertificate, _host.GetInfo().State);
        Assert.Equal("CN=own.example.org", (await _authority.ConnectAsync())?.Subject);

        File.Delete(_settings.CertificatePath);
        await UpdateAsync();

        Assert.Equal(RemoteAccessProblem.CertificateUnreadable, _host.GetInfo().Problem);
        Assert.Null(await _authority.ConnectAsync());
    }

    private Task<TimeSpan> UpdateAsync() => _host.UpdateAsync(TestContext.Current.CancellationToken);

    private RemoteAccessHost CreateHost()
    {
        var configuration = new Mock<IConfigurationManager>();
        configuration.Setup(x => x.GetConfiguration(NetworkConfigurationStore.StoreKey)).Returns(_settings);
        var paths = new Mock<IApplicationPaths>();
        paths.Setup(x => x.DataPath).Returns(_folder);
        var startup = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [Tesserafin.Controller.Extensions.ConfigurationExtensions.CertificateAuthorityKey] = FakeCertificateAuthority.Directory })
            .Build();
        return new RemoteAccessHost(
            NullLogger<RemoteAccessHost>.Instance,
            configuration.Object,
            paths.Object,
            _network.Object,
            _certificates,
            _authority,
            startup,
            _clock);
    }

    /// <summary>
    /// Connects as a device that knows only the root of the authority: the server must send the one in between.
    /// </summary>
    private async Task AssertTrustedAsync(string name)
    {
        using var socket = new System.Net.Sockets.TcpClient();
        await socket.ConnectAsync(IPAddress.Loopback, _authority.ServerPort, TestContext.Current.CancellationToken);
        await using var stream = new System.Net.Security.SslStream(socket.GetStream());
        await stream.AuthenticateAsClientAsync(
            new System.Net.Security.SslClientAuthenticationOptions
            {
                TargetHost = name,
                CertificateChainPolicy = new X509ChainPolicy
                {
                    TrustMode = X509ChainTrustMode.CustomRootTrust,
                    CustomTrustStore = { _authority.Root },
                    RevocationMode = X509RevocationMode.NoCheck
                }
            },
            TestContext.Current.CancellationToken);
        Assert.True(stream.IsAuthenticated);
    }

    private sealed class Clock : TimeProvider
    {
        private DateTimeOffset _now = DateTimeOffset.UtcNow;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan time) => _now += time;
    }
}
