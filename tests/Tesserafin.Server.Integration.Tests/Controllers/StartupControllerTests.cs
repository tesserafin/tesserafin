using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Net.Mime;
using System.Text.Json;
using System.Threading.Tasks;
using Tesserafin.Api.Models.StartupDtos;
using Tesserafin.Extensions.Json;
using Xunit;

namespace Tesserafin.Server.Integration.Tests.Controllers
{
    [TestMethodOrderer(typeof(PriorityOrderer))]
    public sealed class StartupControllerTests : IClassFixture<TesserafinApplicationFactory>
    {
        private readonly TesserafinApplicationFactory _factory;
        private readonly JsonSerializerOptions _jsonOptions = JsonDefaults.Options;

        public StartupControllerTests(TesserafinApplicationFactory factory)
        {
            _factory = factory;
        }

        [Fact]
        [Priority(-2)]
        public async Task Configuration_EditConfig_Success()
        {
            var client = _factory.CreateClient();

            var config = new StartupConfigurationDto()
            {
                ServerName = "NewServer",
                UICulture = "NewCulture",
                MetadataCountryCode = "be",
                PreferredMetadataLanguage = "nl"
            };

            using var postResponse = await client.PostAsJsonAsync("/Startup/Configuration", config, _jsonOptions, TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.NoContent, postResponse.StatusCode);

            using var getResponse = await client.GetAsync("/Startup/Configuration", TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.OK, getResponse.StatusCode);
            Assert.Equal(MediaTypeNames.Application.Json, getResponse.Content.Headers.ContentType?.MediaType);

            var newConfig = await getResponse.Content.ReadFromJsonAsync<StartupConfigurationDto>(_jsonOptions, TestContext.Current.CancellationToken);
            Assert.Equal(config.ServerName, newConfig!.ServerName);
            Assert.Equal(config.UICulture, newConfig.UICulture);
            Assert.Equal(config.MetadataCountryCode, newConfig.MetadataCountryCode);
            Assert.Equal(config.PreferredMetadataLanguage, newConfig.PreferredMetadataLanguage);
        }

        [Fact]
        [Priority(-2)]
        public async Task User_DefaultUser_NameWithoutPassword()
        {
            var client = _factory.CreateClient();

            using var response = await client.GetAsync("/Startup/User", TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(MediaTypeNames.Application.Json, response.Content.Headers.ContentType?.MediaType);

            var user = await response.Content.ReadFromJsonAsync<StartupUserDto>(_jsonOptions, TestContext.Current.CancellationToken);
            Assert.NotNull(user);
            Assert.NotNull(user.Name);
            Assert.NotEmpty(user.Name);
            Assert.Null(user.Password);
        }

        [Fact]
        [Priority(-3)]
        public async Task CompleteWizard_WithoutPassword_Refused()
        {
            var client = _factory.CreateClient();

            using var early = await client.PostAsync("/Startup/Complete", null, TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.BadRequest, early.StatusCode);

            using var created = await client.GetAsync("/Startup/User", TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.OK, created.StatusCode);
            using var response = await client.PostAsync("/Startup/Complete", null, TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        [Theory]
        [InlineData("")]
        [InlineData("        ")]
        [InlineData("1234567")]
        [Priority(-2)]
        public async Task User_ShortPassword_Refused(string password)
        {
            var client = _factory.CreateClient();
            var before = await client.GetFromJsonAsync<StartupUserDto>("/Startup/User", _jsonOptions, TestContext.Current.CancellationToken);

            using var response = await client.PostAsJsonAsync("/Startup/User", new StartupUserDto { Name = "Refused", Password = password }, _jsonOptions, TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

            var after = await client.GetFromJsonAsync<StartupUserDto>("/Startup/User", _jsonOptions, TestContext.Current.CancellationToken);
            Assert.Equal(before!.Name, after!.Name);
        }

        [Fact]
        [Priority(-1)]
        public async Task User_EditUser_Success()
        {
            var client = _factory.CreateClient();

            var user = new StartupUserDto()
            {
                Name = "NewName",
                Password = "NewPassword"
            };

            var postResponse = await client.PostAsJsonAsync("/Startup/User", user, _jsonOptions, TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.NoContent, postResponse.StatusCode);

            var getResponse = await client.GetAsync("/Startup/User", TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.OK, getResponse.StatusCode);
            Assert.Equal(MediaTypeNames.Application.Json, getResponse.Content.Headers.ContentType?.MediaType);

            var newUser = await getResponse.Content.ReadFromJsonAsync<StartupUserDto>(_jsonOptions, TestContext.Current.CancellationToken);
            Assert.NotNull(newUser);
            Assert.Equal(user.Name, newUser.Name);
            Assert.Null(newUser.Password);
        }

        [Fact]
        [Priority(0)]
        public async Task CompleteWizard_Success()
        {
            var client = _factory.CreateClient();

            var response = await client.PostAsync("/Startup/Complete", new ByteArrayContent(Array.Empty<byte>()), TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        }

        [Fact]
        [Priority(1)]
        public async Task GetFirstUser_CompleteWizard_Unauthorized()
        {
            var client = _factory.CreateClient();

            using var response = await client.GetAsync("/Startup/User", TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }
    }
}
