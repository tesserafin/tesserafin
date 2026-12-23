using System.Threading.Tasks;
using Tesserafin.Model.Channels;
using Tesserafin.Model.Querying;

namespace Tesserafin.Controller.Channels
{
    /// <summary>
    /// The channels a user's views list, as entities: a lookup-only part of <see cref="IChannelManager"/>.
    /// </summary>
    /// <remarks>
    /// A channel that was never refreshed has no item yet and is left out. Creating that item stays with
    /// <c>ChannelManager</c>, which needs <c>IProviderManager</c> for it. The constructor graph of this
    /// port must not reach <see cref="IChannelManager"/>, <c>ILibraryManager</c>, <c>IUserViewManager</c>
    /// or <c>ILiveTvManager</c>: all of them are built on the user views.
    /// </remarks>
    public interface IChannelCatalog
    {
        /// <summary>
        /// Gets the channels matching <paramref name="query"/>: the ones its user may see and has enabled,
        /// with paging. <c>IsFavorite</c> and <c>RefreshLatestChannelItems</c> are not supported.
        /// </summary>
        /// <param name="query">The channel query.</param>
        /// <returns>The matching channels.</returns>
        Task<QueryResult<Channel>> GetChannelsAsync(ChannelQuery query);
    }
}
