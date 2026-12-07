using System;
using System.Threading;
using System.Threading.Tasks;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Library;

namespace Tesserafin.Controller.Providers;

/// <summary>Selects and runs the registered metadata service for a single catalogue item.</summary>
public interface IItemMetadataDispatcher
{
    /// <summary>
    /// Refreshes an item: first the items it owns on disk (extras, alternate versions, folder children
    /// of a local folder), then its own metadata. A failure in the first step is logged and the item's
    /// own refresh still runs, saving it when the first step changed anything; cancellation propagates.
    /// </summary>
    /// <param name="item">The item to refresh.</param>
    /// <param name="options">The metadata and image refresh options.</param>
    /// <param name="cancellationToken">Cancels the refresh.</param>
    /// <returns>The kinds of changes made by the item's own refresh.</returns>
    Task<ItemUpdateType> RefreshItemAsync(BaseItem item, MetadataRefreshOptions options, CancellationToken cancellationToken);

    /// <summary>Refreshes the item with its registered metadata service.</summary>
    /// <param name="item">The item to refresh.</param>
    /// <param name="options">The metadata and image refresh options.</param>
    /// <param name="cancellationToken">Cancels the refresh.</param>
    /// <returns>The kinds of changes made by the refresh.</returns>
    Task<ItemUpdateType> RefreshSingleItem(BaseItem item, MetadataRefreshOptions options, CancellationToken cancellationToken);
}
