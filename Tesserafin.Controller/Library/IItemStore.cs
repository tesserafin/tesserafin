using System;
using Tesserafin.Controller.Entities;

namespace Tesserafin.Controller.Library
{
    /// <summary>
    /// Item ids, and saving one new item: what creating a named or shadow user view needs.
    /// </summary>
    /// <remarks>
    /// This is not a general way to write items; <see cref="IItemWriteCommands"/> is. The constructor graph
    /// of this port must not reach <see cref="ILibraryManager"/>, <see cref="IUserViewManager"/>,
    /// <c>IChannelManager</c> or <c>ILiveTvManager</c>.
    /// </remarks>
    public interface IItemStore
    {
        /// <summary>
        /// Computes the deterministic id for an item from its resolve key and type. Pure function of
        /// the server configuration (program-data path normalization, case sensitivity) and an MD5
        /// hash of <paramref name="type"/>'s full name plus the (possibly normalized) key - mirrors
        /// <c>LibraryManager.GetNewItemId</c> exactly, including its always-<c>false</c>
        /// case-insensitivity forcing (the private <c>forceCaseInsensitive: true</c> overload used
        /// internally for alternate-version resolution is out of scope for this port).
        /// </summary>
        /// <param name="key">The resolve key (e.g. a path or a synthetic named-view key).</param>
        /// <param name="type">The item type used to namespace the id.</param>
        /// <returns>The deterministic <see cref="Guid"/> for this key/type pair.</returns>
        Guid GetNewItemId(string key, Type type);

        /// <summary>
        /// Persists and registers a single item, mirroring the subset of
        /// <c>LibraryManager.CreateItems</c> actually exercised by named/shadow user-view creation:
        /// save then register, in that order, with no rollback if registration fails after a
        /// successful save. See the concrete implementation's remarks for the exact characterized
        /// failure semantics.
        /// </summary>
        /// <param name="item">The item to create.</param>
        /// <param name="parent">
        /// The parent, if any. At the real call sites (<c>GetNamedView</c>/<c>GetShadowView</c>) this
        /// is always <c>null</c>; the shared change publisher uses this exact value as
        /// <see cref="ItemChangeEventArgs.Parent"/> (no id-based parent lookup fallback - this port
        /// has no item-lookup dependency).
        /// </param>
        void CreateItem(BaseItem item, BaseItem? parent);

        /// <summary>
        /// Registers an already-persisted item in the item cache. Pure pass-through, mirroring
        /// <c>LibraryManager.RegisterItem</c>.
        /// </summary>
        /// <param name="item">The item to register.</param>
        void RegisterItem(BaseItem item);
    }
}
