using System;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Tesserafin.Controller.Configuration;
using Tesserafin.Controller.Library;
using Tesserafin.Controller.Providers;
using Tesserafin.Model.IO;
using Tesserafin.Providers.Plugins.Omdb;
using Tesserafin.Providers.Tests.Plugins;
using Xunit;

namespace Tesserafin.Providers.Tests.Omdb
{
    [Collection(ProviderPluginStaticState.Name)]
    public sealed class OmdbSearchTests : IDisposable
    {
        private readonly TempDirectory _root = new();

        public OmdbSearchTests()
        {
            var plugin = new Plugin(ProviderPluginHarness.ApplicationPaths(_root.Path), ProviderPluginHarness.XmlSerializer());
            plugin.Configuration.OmdbApiKey = ProviderPluginHarness.SyntheticKey(8);
        }

        public void Dispose() => _root.Dispose();

        // OMDb answers 401 in both cases.
        [Theory]
        [InlineData("Invalid API key!", HttpStatusCode.Unauthorized)]
        [InlineData("Request limit reached!", HttpStatusCode.TooManyRequests)]
        public async Task GetSearchResults_TellsARefusedKeyFromASpentQuota(string error, HttpStatusCode expected)
        {
            using var handler = new RefusingHandler($$"""{"Response":"False","Error":"{{error}}"}""");
            using var client = new HttpClient(handler);
            var clients = new Mock<IHttpClientFactory>(MockBehavior.Strict);
            clients.Setup(c => c.CreateClient(It.IsAny<string>())).Returns(client);
            var names = new Mock<IItemNamingService>();
            names.Setup(n => n.ParseName(It.IsAny<string>())).Returns(new ItemLookupInfo { Name = "Lost" });
            var provider = new OmdbItemProvider(
                clients.Object,
                names.Object,
                Mock.Of<IFileSystem>(),
                Mock.Of<IServerConfigurationManager>(),
                NullLogger<OmdbItemProvider>.Instance);

            var exception = await Assert.ThrowsAsync<HttpRequestException>(
                () => provider.GetSearchResults(new SeriesInfo { Name = "Lost" }, TestContext.Current.CancellationToken));

            Assert.Equal(expected, exception.StatusCode);
        }

        private sealed class RefusingHandler(string body) : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
                => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized) { Content = new StringContent(body) });
        }
    }
}
