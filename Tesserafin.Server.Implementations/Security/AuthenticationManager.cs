using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Tesserafin.Controller.Security;
using Tesserafin.Data.Entities.Security;
using Tesserafin.Data.Enums;
using Tesserafin.Database.Implementations;

namespace Tesserafin.Server.Implementations.Security
{
    /// <inheritdoc />
    public class AuthenticationManager : IAuthenticationManager
    {
        private readonly IDbContextFactory<TesserafinDbContext> _dbProvider;

        /// <summary>
        /// Initializes a new instance of the <see cref="AuthenticationManager"/> class.
        /// </summary>
        /// <param name="dbProvider">The database provider.</param>
        public AuthenticationManager(IDbContextFactory<TesserafinDbContext> dbProvider)
        {
            _dbProvider = dbProvider;
        }

        /// <inheritdoc />
        public async Task<AuthenticationInfo> CreateApiKey(string name, ApiKeyAccess access)
        {
            var token = AccessTokens.Create();
            var key = new ApiKey(name, AccessTokens.Hash(token), access);
            var dbContext = await _dbProvider.CreateDbContextAsync().ConfigureAwait(false);
            await using (dbContext.ConfigureAwait(false))
            {
                dbContext.ApiKeys.Add(key);

                await dbContext.SaveChangesAsync().ConfigureAwait(false);
            }

            return new AuthenticationInfo
            {
                Id = key.Id,
                AppName = key.Name,
                AccessToken = token,
                Access = key.Access,
                DateCreated = key.DateCreated
            };
        }

        /// <inheritdoc />
        public async Task<IReadOnlyList<AuthenticationInfo>> GetApiKeys()
        {
            var dbContext = await _dbProvider.CreateDbContextAsync().ConfigureAwait(false);
            await using (dbContext.ConfigureAwait(false))
            {
                return await dbContext.ApiKeys
                    .Select(key => new AuthenticationInfo
                    {
                        Id = key.Id,
                        AppName = key.Name,
                        Access = key.Access,
                        DateCreated = key.DateCreated
                    }).ToListAsync().ConfigureAwait(false);
            }
        }

        /// <inheritdoc />
        public async Task<AuthenticationInfo?> FindApiKey(string accessToken)
        {
            var hash = AccessTokens.Hash(accessToken);
            var dbContext = await _dbProvider.CreateDbContextAsync().ConfigureAwait(false);
            await using (dbContext.ConfigureAwait(false))
            {
                return await dbContext.ApiKeys
                    .Where(key => key.AccessTokenHash == hash)
                    .Select(key => new AuthenticationInfo
                    {
                        Id = key.Id,
                        AppName = key.Name,
                        Access = key.Access,
                        DateCreated = key.DateCreated
                    }).FirstOrDefaultAsync().ConfigureAwait(false);
            }
        }

        /// <inheritdoc />
        public async Task DeleteApiKey(int id)
        {
            var dbContext = await _dbProvider.CreateDbContextAsync().ConfigureAwait(false);
            await using (dbContext.ConfigureAwait(false))
            {
                await dbContext.ApiKeys
                    .Where(apiKey => apiKey.Id == id)
                    .ExecuteDeleteAsync()
                    .ConfigureAwait(false);
            }
        }
    }
}
