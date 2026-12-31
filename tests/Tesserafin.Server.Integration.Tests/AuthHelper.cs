using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;
using Tesserafin.Api.Models.StartupDtos;
using Tesserafin.Api.Models.UserDtos;
using Tesserafin.Data.Enums;
using Tesserafin.Extensions;
using Tesserafin.Extensions.Json;
using Tesserafin.Model.Dto;
using Xunit;

namespace Tesserafin.Server.Integration.Tests
{
    public static class AuthHelper
    {
        public const string AuthHeaderName = "Authorization";
        public const string DummyAuthHeader = "MediaBrowser Client=\"Tesserafin.Server%20Integration%20Tests\", DeviceId=\"69420\", Device=\"Apple%20II\", Version=\"10.8.0\"";

        public const string AdministratorPassword = "admin-test-password";

        /// <summary>
        /// Goes through the setup of a new server, whose administrator gets <see cref="AdministratorPassword"/>.
        /// </summary>
        /// <param name="client">A client of the server.</param>
        /// <returns>The name of the administrator.</returns>
        public static async Task<string> CompleteSetupAsync(HttpClient client)
        {
            var user = await client.GetFromJsonAsync<StartupUserDto>("/Startup/User", JsonDefaults.Options);
            user!.Password = AdministratorPassword;
            using var userResponse = await client.PostAsJsonAsync("/Startup/User", user, JsonDefaults.Options);
            Assert.Equal(HttpStatusCode.NoContent, userResponse.StatusCode);

            using var completeResponse = await client.PostAsync("/Startup/Complete", null);
            Assert.Equal(HttpStatusCode.NoContent, completeResponse.StatusCode);

            return user.Name!;
        }

        public static async Task<string> CompleteStartupAsync(HttpClient client)
        {
            var jsonOptions = JsonDefaults.Options;
            var name = await CompleteSetupAsync(client);

            using var httpRequest = new HttpRequestMessage(HttpMethod.Post, "/Users/AuthenticateByName");
            httpRequest.Headers.TryAddWithoutValidation(AuthHeaderName, DummyAuthHeader);
            httpRequest.Content = JsonContent.Create(
                new AuthenticateUserByName()
                {
                    Username = name,
                    Pw = AdministratorPassword,
                },
                options: jsonOptions);

            using var authResponse = await client.SendAsync(httpRequest);
            authResponse.EnsureSuccessStatusCode();

            var auth = await authResponse.Content.ReadFromJsonAsync<AuthenticationResultDto>(jsonOptions);

            return auth!.AccessToken;
        }

        public static async Task<UserDto> GetUserDtoAsync(HttpClient client)
        {
            using var response = await client.GetAsync("Users/Me");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var userDto = await response.Content.ReadFromJsonAsync<UserDto>(JsonDefaults.Options);
            Assert.NotNull(userDto);
            return userDto;
        }

        public static async Task<BaseItemDto> GetRootFolderDtoAsync(HttpClient client, Guid userId = default)
        {
            if (userId.IsEmpty())
            {
                var userDto = await GetUserDtoAsync(client);
                userId = userDto.Id;
            }

            var response = await client.GetAsync($"Items/Root?userId={userId}");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var rootDto = await response.Content.ReadFromJsonAsync<BaseItemDto>(JsonDefaults.Options);
            Assert.NotNull(rootDto);
            return rootDto;
        }

        /// <summary>
        /// Makes an API key.
        /// </summary>
        /// <param name="admin">The client of an administrator.</param>
        /// <param name="app">The name of the key.</param>
        /// <param name="access">What the key opens.</param>
        /// <returns>The access token of the key, which only this answer holds.</returns>
        public static async Task<string> CreateApiKeyAsync(HttpClient admin, string app, ApiKeyAccess access = ApiKeyAccess.Everything)
        {
            using var response = await admin.PostAsync($"/Auth/Keys?app={app}&access={access}", null, TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var key = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
            return key.GetProperty("AccessToken").GetString()!;
        }

        public static void AddAuthHeader(this HttpHeaders headers, string accessToken)
        {
            headers.Add(AuthHeaderName, DummyAuthHeader + $", Token={accessToken}");
        }

        private sealed class AuthenticationResultDto
        {
            public string AccessToken { get; set; } = string.Empty;

            public string ServerId { get; set; } = string.Empty;
        }
    }
}
