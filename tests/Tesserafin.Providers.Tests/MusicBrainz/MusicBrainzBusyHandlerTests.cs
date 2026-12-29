using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using Tesserafin.Providers.Plugins.MusicBrainz;
using Xunit;

namespace Tesserafin.Providers.Tests.MusicBrainz
{
    public sealed class MusicBrainzBusyHandlerTests
    {
        private static readonly Uri _address = new("https://musicbrainz.org/ws/2/release/");

        private readonly NoWaitClock _clock = new();

        [Fact]
        public async Task ABusyServer_IsAskedAgain_AfterTheTimeItGives()
        {
            using var server = new Server(Busy(TimeSpan.FromSeconds(3)), Busy(TimeSpan.Zero), Busy((TimeSpan?)null), Busy(TimeSpan.FromHours(1)), Busy(_clock.GetUtcNow().AddSeconds(5)));
            using var client = CreateClient(server);

            using var response = await client.GetAsync(_address, TestContext.Current.CancellationToken);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(6, server.Requests);
            Assert.Equal([3, 1, 1, 10, 5], _clock.Waits);
        }

        [Fact]
        public async Task AServerThatStaysBusy_IsLeftAloneInTheEnd()
        {
            using var server = new Server(always: HttpStatusCode.ServiceUnavailable);
            using var client = CreateClient(server);

            using var response = await client.GetAsync(_address, TestContext.Current.CancellationToken);

            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            Assert.Equal(MusicBrainzBusyHandler.MaxTries, server.Requests);
        }

        [Fact]
        public async Task AnotherFailure_IsNotTriedAgain()
        {
            using var server = new Server(always: HttpStatusCode.NotFound);
            using var client = CreateClient(server);

            using var response = await client.GetAsync(_address, TestContext.Current.CancellationToken);

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal(1, server.Requests);
        }

        private static Func<HttpResponseMessage> Busy(TimeSpan? retryAfter)
            => Busy(retryAfter is { } delta ? new RetryConditionHeaderValue(delta) : null);

        private static Func<HttpResponseMessage> Busy(DateTimeOffset retryAt)
            => Busy(new RetryConditionHeaderValue(retryAt));

        private static Func<HttpResponseMessage> Busy(RetryConditionHeaderValue? retryAfter)
            => () =>
            {
                var response = new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
                response.Headers.RetryAfter = retryAfter;
                return response;
            };

        private HttpClient CreateClient(HttpMessageHandler server)
            => new(new MusicBrainzBusyHandler(_clock) { InnerHandler = server });

        private sealed class Server(params Func<HttpResponseMessage>[] first) : HttpMessageHandler
        {
            private readonly HttpStatusCode _always = HttpStatusCode.OK;

            public Server(HttpStatusCode always)
                : this()
            {
                _always = always;
            }

            public int Requests { get; private set; }

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
                => Task.FromResult(Requests++ < first.Length ? first[Requests - 1]() : new HttpResponseMessage(_always));
        }

        /// <summary>
        /// Ends each wait at once and keeps how long it was.
        /// </summary>
        private sealed class NoWaitClock : TimeProvider
        {
            private readonly DateTimeOffset _now = new(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);

            public List<double> Waits { get; } = [];

            public override DateTimeOffset GetUtcNow() => _now;

            public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
            {
                Waits.Add(dueTime.TotalSeconds);
                return base.CreateTimer(callback, state, TimeSpan.Zero, period);
            }
        }
    }
}
