using System;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Moq;
using Tesserafin.Common;
using Tesserafin.Common.Net;
using Tesserafin.Controller.Configuration;
using Tesserafin.Controller.Updates;
using Tesserafin.Model.Configuration;
using Tesserafin.Server.Core.Updates;
using Xunit;

namespace Tesserafin.Server.Implementations.Tests.Updates;

public sealed class UpdateCheckTests : IDisposable
{
    private const string Notes = "https://github.com/tesserafin/tesserafin/releases/tag/v";

    private readonly ServerConfiguration _configuration = new();
    private readonly Mock<TimeProvider> _time = new();
    private readonly Site _site = new();
    private DateTimeOffset _now = new(2026, 12, 29, 12, 0, 0, TimeSpan.Zero);

    public UpdateCheckTests()
    {
        _time.Setup(t => t.GetUtcNow()).Returns(() => _now);
    }

    public void Dispose() => _site.Dispose();

    [Theory]
    [InlineData("0.3.0", "v0.3.0 pre", null)]
    [InlineData("0.3.0", "v0.4.0 pre, v0.3.0 pre", "0.4.0")]
    [InlineData("0.9.0", "v0.10.0 pre, v0.9.0 pre", "0.10.0")]
    [InlineData("0.4.0", "v0.3.0 pre", null)]
    [InlineData("0.9.0", "v1.0.0, v0.9.0 pre", "1.0.0")]
    [InlineData("1.0.0", "v1.1.0 pre, v1.0.1, v1.0.0", "1.0.1")]
    [InlineData("1.0.0", "v1.1.0 pre", null)]
    [InlineData("0.3.0", "nightly, v2, v0.4.0-rc.1 pre, 0.5.0 pre, v0.6.0.1 pre", null)]
    [InlineData("0.3.0", "", null)]
    public async Task ThePublishedVersions_GiveTheNewerOne(string own, string published, string? newer)
    {
        _site.Answers(published);
        using var check = Create(own);

        var expected = newer is null ? new UpdateReport(UpdateState.Current) : new UpdateReport(UpdateState.Available, newer, Notes + newer);
        Assert.Equal(expected, await check.CheckAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task GitHubIsAskedOnceADay()
    {
        _site.Answers("v0.3.0 pre");
        using var check = Create("0.3.0");
        await check.CheckAsync(TestContext.Current.CancellationToken);
        _site.Answers("v0.4.0 pre");

        _now += TimeSpan.FromHours(23);
        Assert.Equal(UpdateState.Current, (await check.CheckAsync(TestContext.Current.CancellationToken)).State);
        Assert.Equal(1, _site.Asked);

        _now += TimeSpan.FromHours(1);
        Assert.Equal(UpdateState.Available, (await check.CheckAsync(TestContext.Current.CancellationToken)).State);
        Assert.Equal(2, _site.Asked);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, "[]")]
    [InlineData(HttpStatusCode.OK, "<html>")]
    [InlineData(null, "")]
    public async Task WithoutAnAnswer_ItIsAskedAgainAnHourLater(HttpStatusCode? status, string body)
    {
        _site.Answer = () => status is { } code ? new HttpResponseMessage(code) { Content = new StringContent(body, Encoding.UTF8, "application/json") } : throw new HttpRequestException("no route");
        using var check = Create("0.3.0");

        Assert.Equal(new UpdateReport(UpdateState.Unreachable), await check.CheckAsync(TestContext.Current.CancellationToken));
        await check.CheckAsync(TestContext.Current.CancellationToken);
        Assert.Equal(1, _site.Asked);

        _now += TimeSpan.FromHours(1);
        _site.Answers("v0.4.0 pre");
        Assert.Equal(UpdateState.Available, (await check.CheckAsync(TestContext.Current.CancellationToken)).State);
    }

    [Fact]
    public async Task TurnedOff_NothingIsAsked()
    {
        _configuration.EnableUpdateCheck = false;
        using var check = Create("0.3.0");

        Assert.Equal(new UpdateReport(UpdateState.Off), await check.CheckAsync(TestContext.Current.CancellationToken));
        Assert.Equal(0, _site.Asked);
    }

    private UpdateCheck Create(string version)
    {
        var host = new Mock<IApplicationHost>();
        host.Setup(h => h.ApplicationVersion).Returns(Version.Parse(version + ".0"));
        var configuration = new Mock<IServerConfigurationManager>();
        configuration.Setup(c => c.Configuration).Returns(_configuration);
        var clients = new Mock<IHttpClientFactory>();
        clients.Setup(c => c.CreateClient(NamedClient.Default)).Returns(() => new HttpClient(_site, false));
        return new UpdateCheck(host.Object, configuration.Object, clients.Object, _time.Object);
    }

    private sealed class Site : HttpMessageHandler
    {
        public Func<HttpResponseMessage> Answer { get; set; } = () => new HttpResponseMessage(HttpStatusCode.OK);

        public int Asked { get; private set; }

        public void Answers(string published)
        {
            var releases = Array.ConvertAll(
                published.Split(", ", StringSplitOptions.RemoveEmptyEntries),
                release => $$"""{"tag_name":"{{release.Split(' ')[0]}}","prerelease":{{(release.EndsWith(" pre", StringComparison.Ordinal) ? "true" : "false")}},"draft":false}""");
            Answer = () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent($"[{string.Join(',', releases)}]", Encoding.UTF8, "application/json") };
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Asked++;
            return Task.FromResult(Answer());
        }
    }
}
