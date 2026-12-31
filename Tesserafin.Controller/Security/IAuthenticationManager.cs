using System.Collections.Generic;
using System.Threading.Tasks;
using Tesserafin.Data.Enums;

namespace Tesserafin.Controller.Security
{
    /// <summary>
    /// Handles the retrieval and storage of API keys.
    /// </summary>
    public interface IAuthenticationManager
    {
        /// <summary>
        /// Creates an API key.
        /// </summary>
        /// <param name="name">The name of the key.</param>
        /// <param name="access">What the key opens.</param>
        /// <returns>The key, with its access token, which the server does not keep.</returns>
        Task<AuthenticationInfo> CreateApiKey(string name, ApiKeyAccess access);

        /// <summary>
        /// Gets the API keys.
        /// </summary>
        /// <returns>A task representing the retrieval of the API keys.</returns>
        Task<IReadOnlyList<AuthenticationInfo>> GetApiKeys();

        /// <summary>
        /// Finds the API key that an application presents.
        /// </summary>
        /// <param name="accessToken">The access token of the key.</param>
        /// <returns>The key, without its access token, or nothing.</returns>
        Task<AuthenticationInfo?> FindApiKey(string accessToken);

        /// <summary>
        /// Deletes an API key.
        /// </summary>
        /// <param name="id">The id of the key.</param>
        /// <returns>A task representing the deletion of the API key.</returns>
        Task DeleteApiKey(int id);
    }
}
