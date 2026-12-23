using System.Threading.Tasks;
using Xunit;

namespace Tesserafin.Server.Integration.Tests
{
    /// <summary>
    /// The contract endpoint, <c>/api-docs/openapi.json</c>, answers with JSON. What the contract says
    /// is checked by <see cref="OpenApiContractTests"/>.
    /// </summary>
    public sealed class OpenApiSpecTests : IClassFixture<TesserafinApplicationFactory>
    {
        private readonly TesserafinApplicationFactory _factory;

        /// <summary>
        /// Initializes a new instance of the <see cref="OpenApiSpecTests"/> class.
        /// </summary>
        /// <param name="factory">The application factory.</param>
        public OpenApiSpecTests(TesserafinApplicationFactory factory)
        {
            _factory = factory;
        }

        /// <summary>
        /// The contract is served as UTF-8 JSON.
        /// </summary>
        /// <returns>A task.</returns>
        [Fact]
        public async Task GetSpec_ReturnsCorrectResponse()
        {
            // Arrange
            var client = _factory.CreateClient();

            // Act
            var response = await client.GetAsync("/api-docs/openapi.json", TestContext.Current.CancellationToken);

            // Assert
            response.EnsureSuccessStatusCode();
            Assert.Equal("application/json; charset=utf-8", response.Content.Headers.ContentType?.ToString());
        }
    }
}
