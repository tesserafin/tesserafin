using System;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;
using Tesserafin.Api.Models.UserDtos;
using Tesserafin.Extensions.Json;
using Tesserafin.Model.Dto;
using Xunit;

namespace Tesserafin.Server.Integration.Tests.Controllers
{
    [TestMethodOrderer(typeof(PriorityOrderer))]
    public sealed class UserControllerTests : IClassFixture<TesserafinApplicationFactory>
    {
        private const string TestUsername = "testUser01";

        private readonly TesserafinApplicationFactory _factory;
        private readonly JsonSerializerOptions _jsonOptions = JsonDefaults.Options;
        private static string? _accessToken;
        private static Guid _testUserId = Guid.Empty;

        public UserControllerTests(TesserafinApplicationFactory factory)
        {
            _factory = factory;
        }

        private Task<HttpResponseMessage> CreateUserByName(HttpClient httpClient, CreateUserByName request)
            => httpClient.PostAsJsonAsync("Users/New", request, _jsonOptions);

        private Task<HttpResponseMessage> UpdateUserPassword(HttpClient httpClient, Guid userId, UpdateUserPassword request)
            => httpClient.PostAsJsonAsync($"Users/Password?userId={userId:N}", request, _jsonOptions);

        [Fact]
        [Priority(3)]
        public async Task TemporaryPassword_RestrictsSessionUntilChanged()
        {
            var cancellation = TestContext.Current.CancellationToken;
            using var admin = _factory.CreateClient();
            admin.DefaultRequestHeaders.AddAuthHeader(_accessToken ??= await AuthHelper.CompleteStartupAsync(admin));
            var account = new CreateUserByName { Name = "temporary-user", Password = "Temporary-606!", MustUpdatePassword = true };
            using var created = await CreateUserByName(admin, account);
            created.EnsureSuccessStatusCode();

            using var client = _factory.CreateClient();
            using var login = new HttpRequestMessage(HttpMethod.Post, "/Users/AuthenticateByName");
            login.Headers.TryAddWithoutValidation(AuthHelper.AuthHeaderName, AuthHelper.DummyAuthHeader.Replace("69420", "606", StringComparison.Ordinal));
            login.Content = JsonContent.Create(new AuthenticateUserByName { Username = account.Name, Pw = account.Password }, options: _jsonOptions);
            using var response = await client.SendAsync(login, cancellation);
            response.EnsureSuccessStatusCode();
            var session = await response.Content.ReadFromJsonAsync<JsonElement>(_jsonOptions, cancellation);
            Assert.True(session.GetProperty("User").GetProperty("MustUpdatePassword").GetBoolean());
            client.DefaultRequestHeaders.AddAuthHeader(session.GetProperty("AccessToken").GetString()!);

            using var denied = await client.GetAsync("Users/Me", cancellation);
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
            var change = new UpdateUserPassword { CurrentPw = account.Password, NewPw = account.Password };
            using var reused = await client.PostAsJsonAsync("Users/Password", change, _jsonOptions, cancellation);
            Assert.Equal(HttpStatusCode.Forbidden, reused.StatusCode);
            change.NewPw = "Personal-606!";
            change.ResetPassword = true;
            using var reset = await client.PostAsJsonAsync("Users/Password", change, _jsonOptions, cancellation);
            Assert.Equal(HttpStatusCode.Forbidden, reset.StatusCode);
            change.ResetPassword = false;
            change.CurrentPw = "incorrect";
            using var invalid = await client.PostAsJsonAsync("Users/Password", change, _jsonOptions, cancellation);
            Assert.Equal(HttpStatusCode.Forbidden, invalid.StatusCode);
            change.CurrentPw = account.Password;
            using var changed = await client.PostAsJsonAsync("Users/Password", change, _jsonOptions, cancellation);
            Assert.Equal(HttpStatusCode.NoContent, changed.StatusCode);
            using var restored = await client.GetAsync("Users/Me", cancellation);
            restored.EnsureSuccessStatusCode();
            var viewer = await restored.Content.ReadFromJsonAsync<UserDto>(_jsonOptions, cancellation);
            Assert.False(viewer!.MustUpdatePassword);
        }

        [Fact]
        [Priority(-1)]
        public async Task GetPublicUsers_Valid_Success()
        {
            var client = _factory.CreateClient();

            using var response = await client.GetAsync("Users/Public", TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var users = await response.Content.ReadFromJsonAsync<UserDto[]>(_jsonOptions, TestContext.Current.CancellationToken);
            // User are hidden by default
            Assert.NotNull(users);
            Assert.Empty(users);
        }

        [Fact]
        [Priority(-1)]
        public async Task GetUsers_Valid_Success()
        {
            var client = _factory.CreateClient();
            client.DefaultRequestHeaders.AddAuthHeader(_accessToken ??= await AuthHelper.CompleteStartupAsync(client));

            using var response = await client.GetAsync("Users", TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var users = await response.Content.ReadFromJsonAsync<UserDto[]>(_jsonOptions, TestContext.Current.CancellationToken);
            Assert.NotNull(users);
            Assert.Single(users);
        }

        [Fact]
        [Priority(-1)]
        public async Task Me_Valid_Success()
        {
            var client = _factory.CreateClient();
            client.DefaultRequestHeaders.AddAuthHeader(_accessToken ??= await AuthHelper.CompleteStartupAsync(client));

            _ = await AuthHelper.GetUserDtoAsync(client);
        }

        [Fact]
        [Priority(0)]
        public async Task New_Valid_Success()
        {
            var client = _factory.CreateClient();

            // access token can't be null here as the previous test populated it
            client.DefaultRequestHeaders.AddAuthHeader(_accessToken!);

            var createRequest = new CreateUserByName()
            {
                Name = TestUsername
            };

            using var response = await CreateUserByName(client, createRequest);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var user = await response.Content.ReadFromJsonAsync<UserDto>(_jsonOptions, TestContext.Current.CancellationToken);
            Assert.Equal(TestUsername, user!.Name);

            _testUserId = user.Id;

            Console.WriteLine(user.Id.ToString("N", CultureInfo.InvariantCulture));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("‼️")]
        [Priority(0)]
        public async Task New_Invalid_Fail(string? username)
        {
            var client = _factory.CreateClient();

            // access token can't be null here as the previous test populated it
            client.DefaultRequestHeaders.AddAuthHeader(_accessToken!);

            var createRequest = new CreateUserByName()
            {
                Name = username!
            };

            using var response = await CreateUserByName(client, createRequest);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        [Fact]
        [Priority(0)]
        public async Task Delete_DoesntExist_NotFound()
        {
            var client = _factory.CreateClient();

            // access token can't be null here as the previous test populated it
            client.DefaultRequestHeaders.AddAuthHeader(_accessToken!);

            using var response = await client.DeleteAsync($"User/{Guid.NewGuid()}", TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        [Fact]
        [Priority(1)]
        public async Task UpdateUserPassword_Valid_Success()
        {
            var client = _factory.CreateClient();
            client.DefaultRequestHeaders.AddAuthHeader(_accessToken!);

            var createRequest = new UpdateUserPassword()
            {
                NewPw = "4randomPa$$word"
            };

            using var response = await UpdateUserPassword(client, _testUserId, createRequest);
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        }

        [Fact]
        [Priority(2)]
        public async Task UpdateUserPassword_Empty_RemoveSetPassword()
        {
            var client = _factory.CreateClient();

            client.DefaultRequestHeaders.AddAuthHeader(_accessToken!);

            var createRequest = new UpdateUserPassword()
            {
                CurrentPw = "4randomPa$$word",
            };

            using var response = await UpdateUserPassword(client, _testUserId, createRequest);
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        }

        [Fact]
        [Priority(2)]
        public async Task UpdateUser_UsernameCaseDifference_Success()
        {
            var client = _factory.CreateClient();

            client.DefaultRequestHeaders.AddAuthHeader(_accessToken!);

            using var response = await client.GetAsync("Users/" + _testUserId, TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var userDto = await response.Content.ReadFromJsonAsync<UserDto>(JsonDefaults.Options, TestContext.Current.CancellationToken);
            Assert.NotNull(userDto);

            userDto.Name = userDto.Name.ToLowerInvariant();

            using var response2 = await client.PostAsJsonAsync($"Users?userId={_testUserId}", userDto, _jsonOptions, TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.NoContent, response2.StatusCode);

            using var response3 = await client.GetAsync("Users/" + _testUserId, TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var newUserDto = await response3.Content.ReadFromJsonAsync<UserDto>(JsonDefaults.Options, TestContext.Current.CancellationToken);
            Assert.NotNull(newUserDto);
            Assert.Equal(userDto.Name, newUserDto.Name);

            // Sanity check, make sure we're testing something
            Assert.NotEqual(TestUsername, userDto.Name);
        }

        [Fact]
        [Priority(3)]
        public async Task Administrator_NeedsAPasswordOfEightCharacters()
        {
            var client = _factory.CreateClient();
            client.DefaultRequestHeaders.AddAuthHeader(_accessToken!);

            Assert.Equal(HttpStatusCode.NoContent, await ChangeAsync(string.Empty));
            var user = await client.GetFromJsonAsync<UserDto>("Users/" + _testUserId, _jsonOptions, TestContext.Current.CancellationToken);
            user!.Policy.IsAdministrator = true;
            Assert.Equal(HttpStatusCode.BadRequest, await PromoteAsync());

            // Another user may have a short one, and the server cannot tell: it keeps the hash only.
            Assert.Equal(HttpStatusCode.NoContent, await ChangeAsync("1234567"));
            Assert.Equal(HttpStatusCode.NoContent, await PromoteAsync());

            Assert.Equal(HttpStatusCode.BadRequest, await ChangeAsync("1234567"));
            Assert.Equal(HttpStatusCode.NoContent, await ChangeAsync("12345678"));

            async Task<HttpStatusCode> PromoteAsync()
            {
                using var response = await client.PostAsJsonAsync($"Users/{_testUserId}/Policy", user.Policy, _jsonOptions, TestContext.Current.CancellationToken);
                return response.StatusCode;
            }

            async Task<HttpStatusCode> ChangeAsync(string password)
            {
                using var response = await UpdateUserPassword(client, _testUserId, new UpdateUserPassword { NewPw = password });
                return response.StatusCode;
            }
        }
    }
}
