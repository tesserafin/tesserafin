using System.Net.Http;
using Moq;

namespace Tesserafin.Providers.Tests.Plugins
{
    /// <summary>
    /// Shared scaffolding for the operator-supplied provider credential tests.
    /// </summary>
    public static class ProviderHarness
    {
        /// <summary>
        /// Produces a syntactically valid but entirely fictional API key, assembled at runtime.
        /// </summary>
        /// <param name="length">Number of characters to produce.</param>
        /// <returns>The synthetic key.</returns>
        /// <remarks>
        /// Assembled rather than written as a literal so no credential-shaped constant exists in this
        /// repository's committed bytes, including its tests.
        /// </remarks>
        public static string SyntheticKey(int length)
        {
            var alphabet = string.Concat("abcdef", "012345", "6789");
            return string.Create(length, alphabet, (span, source) =>
            {
                for (var i = 0; i < span.Length; i++)
                {
                    span[i] = source[i % source.Length];
                }
            });
        }

        /// <summary>
        /// Builds an <see cref="IHttpClientFactory"/> whose clients all route through
        /// <paramref name="handler"/>, so a test can observe exactly which requests were issued.
        /// </summary>
        /// <param name="handler">The recording handler.</param>
        /// <returns>The mocked factory.</returns>
        public static IHttpClientFactory HttpClientFactory(RecordingHandler handler)
        {
            var factory = new Mock<IHttpClientFactory>();
            factory
                .Setup(f => f.CreateClient(It.IsAny<string>()))
                .Returns(() => new HttpClient(handler, disposeHandler: false));
            return factory.Object;
        }
    }
}
