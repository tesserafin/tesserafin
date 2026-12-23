using Tesserafin.Controller.Entities;
using Tesserafin.Model.Library;

namespace Tesserafin.Controller.Library
{
    /// <summary>
    /// Lists the views of a user's home. <see cref="IUserViewManager.GetUserViews"/> returns the same list.
    /// </summary>
    /// <remarks>
    /// Sub views and latest items stay on <see cref="IUserViewManager"/>. The constructor graph of this port
    /// must not reach <c>ILibraryManager</c>, <see cref="IUserViewManager"/>, <c>IChannelManager</c> or
    /// <c>ILiveTvManager</c>: the library queries are scoped with it.
    /// </remarks>
    public interface IUserViewCatalog
    {
        /// <summary>
        /// Gets the views of a user's home.
        /// </summary>
        /// <param name="query">Query to use.</param>
        /// <returns>Set of folders.</returns>
        Folder[] GetUserViews(UserViewQuery query);
    }
}
