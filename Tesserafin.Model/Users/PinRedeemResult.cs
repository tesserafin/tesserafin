#pragma warning disable CS1591

using System;

namespace Tesserafin.Model.Users
{
    public class PinRedeemResult
    {
        /// <summary>
        /// Gets or sets a value indicating whether the PIN was accepted.
        /// </summary>
        /// <value><c>true</c> if success; otherwise, <c>false</c>.</value>
        public bool Success { get; set; }

        /// <summary>
        /// Gets or sets the users reset.
        /// </summary>
        /// <value>The users reset.</value>
        public string[] UsersReset { get; set; } = Array.Empty<string>();
    }
}
