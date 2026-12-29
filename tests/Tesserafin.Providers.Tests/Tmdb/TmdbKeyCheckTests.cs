using System;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Moq;
using Tesserafin.Common.Net;
using Tesserafin.Model.MetadataProviders;
using Tesserafin.Providers.Plugins.Tmdb;
using Tesserafin.Providers.Tests.Plugins;
using Xunit;

namespace Tesserafin.Providers.Tests.Tmdb
{
    public sealed class TmdbKeyCheckTests
    {
        private static readonly string _key = ProviderHarness.SyntheticKey(32);

        [Theory]
        [InlineData(HttpStatusCode.OK, ProviderKeyState.Accepted)]
        [InlineData(HttpStatusCode.Unauthorized, ProviderKeyState.Refused)]
        [InlineData(HttpStatusCode.ServiceUnavailable, ProviderKeyState.Unreachable)]
        [InlineData(HttpStatusCode.TooManyRequests, ProviderKeyState.Unreachable)]
        public async Task TheAnswerOfTmdb_GivesTheStateOfTheKey(HttpStatusCode answer, ProviderKeyState expected)
        {
            using var site = new Site(_ => new HttpResponseMessage(answer));

            Assert.Equal(expected, await CheckAsync(site, $" {_key} "));
            Assert.Equal($"https://api.themoviedb.org/3/configuration?api_key={_key}", site.Asked?.AbsoluteUri);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("  ")]
        public async Task WithoutKey_NothingIsAsked(string? key)
        {
            using var site = new Site(_ => new HttpResponseMessage(HttpStatusCode.OK));

            Assert.Equal(ProviderKeyState.Missing, await CheckAsync(site, key));
            Assert.Null(site.Asked);
        }

        [Fact]
        public async Task WithoutNetwork_NothingIsSaidOfTheKey()
        {
            using var site = new Site(_ => throw new HttpRequestException("no route"));

            Assert.Equal(ProviderKeyState.Unreachable, await CheckAsync(site, _key));
        }

        [Fact]
        public async Task ACharacterOfAnAddress_StaysInTheKey()
        {
            using var site = new Site(_ => new HttpResponseMessage(HttpStatusCode.Unauthorized));

            await CheckAsync(site, "a&b=c#d");

            Assert.Equal("?api_key=a%26b%3Dc%23d", site.Asked?.Query);
        }

        private static async Task<ProviderKeyState> CheckAsync(HttpMessageHandler site, string? key)
        {
            using var client = new HttpClient(site, false);
            var clients = new Mock<IHttpClientFactory>();
            clients.Setup(i => i.CreateClient(NamedClient.Default)).Returns(client);
            return await new TmdbKeyCheck(clients.Object).CheckAsync(key, TestContext.Current.CancellationToken);
        }

        private sealed class Site(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
        {
            public Uri? Asked { get; private set; }

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                Asked = request.RequestUri;
                return Task.FromResult(answer(request));
            }
        }
    }
}
