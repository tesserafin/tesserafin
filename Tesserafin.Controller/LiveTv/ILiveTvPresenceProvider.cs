using System.Collections.Generic;
using System.Threading;
using Tesserafin.Controller.Entities;
using Tesserafin.Data.Entities;

namespace Tesserafin.Controller.LiveTv
{
    /// <summary>
    /// Which users have Live TV, and the folder it is shown under: what the user views need from
    /// <c>ILiveTvManager</c>.
    /// </summary>
    /// <remarks>
    /// The constructor graph of this port must not reach <c>ILiveTvManager</c>, <c>IChannelManager</c>,
    /// <c>ILibraryManager</c> or <c>IUserViewManager</c>: all of them are built on the user views.
    /// </remarks>
    public interface ILiveTvPresenceProvider
    {
        /// <summary>
        /// Gets the users who have Live TV: those with the <c>EnableLiveTvAccess</c> permission, when a tuner
        /// host is configured or more than one Live TV service is registered.
        /// </summary>
        /// <returns>The enabled users.</returns>
        IEnumerable<User> GetEnabledUsers();

        /// <summary>
        /// Gets the folder Live TV is shown under. All users share it.
        /// </summary>
        /// <param name="cancellationToken">A cancellation token that can be used to cancel the operation.</param>
        /// <returns>The Live TV folder.</returns>
        Folder GetLiveTvFolder(CancellationToken cancellationToken);
    }
}
