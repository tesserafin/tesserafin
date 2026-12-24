using System.Threading;
using System.Threading.Tasks;
using Tesserafin.Controller.Entities;
using Tesserafin.Model.Providers;

namespace Tesserafin.Controller.Providers;

/// <summary>
/// Searches the metadata providers and reports what each of them answered.
/// </summary>
public interface IRemoteSearchManager
{
    /// <summary>
    /// Searches every provider enabled for the item.
    /// </summary>
    /// <typeparam name="TItemType">The type of item to identify.</typeparam>
    /// <typeparam name="TLookupType">The lookup information of that type.</typeparam>
    /// <param name="searchInfo">The search.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The matches, and the state of every provider.</returns>
    Task<RemoteSearchResponse> SearchAsync<TItemType, TLookupType>(
        RemoteSearchQuery<TLookupType> searchInfo,
        CancellationToken cancellationToken)
        where TItemType : BaseItem, new()
        where TLookupType : ItemLookupInfo;
}
