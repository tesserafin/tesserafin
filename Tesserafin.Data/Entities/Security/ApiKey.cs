using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Tesserafin.Data.Enums;

namespace Tesserafin.Data.Entities.Security
{
    /// <summary>
    /// An entity representing an API key.
    /// </summary>
    public class ApiKey
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="ApiKey"/> class.
        /// </summary>
        /// <param name="name">The name.</param>
        /// <param name="accessTokenHash">The hash of the access token.</param>
        /// <param name="access">What the key opens.</param>
        public ApiKey(string name, string accessTokenHash, ApiKeyAccess access)
        {
            Name = name;
            Access = access;

            AccessTokenHash = accessTokenHash;
            DateCreated = DateTime.UtcNow;
        }

        /// <summary>
        /// Gets the id.
        /// </summary>
        /// <remarks>
        /// Identity, Indexed, Required.
        /// </remarks>
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        public int Id { get; private set; }

        /// <summary>
        /// Gets or sets the date created.
        /// </summary>
        public DateTime DateCreated { get; set; }

        /// <summary>
        /// Gets or sets the date of last activity.
        /// </summary>
        public DateTime DateLastActivity { get; set; }

        /// <summary>
        /// Gets or sets the name.
        /// </summary>
        [MaxLength(64)]
        [StringLength(64)]
        public string Name { get; set; }

        /// <summary>
        /// Gets the hash of the access token. The token itself is only known to who made the key.
        /// </summary>
        public string AccessTokenHash { get; private set; }

        /// <summary>
        /// Gets what the key opens.
        /// </summary>
        public ApiKeyAccess Access { get; private set; }
    }
}
