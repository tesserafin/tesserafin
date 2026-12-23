using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Tesserafin.Common.Extensions;
using Tesserafin.Controller.Channels;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Library;
using Tesserafin.Data.Entities;
using Tesserafin.Extensions;
using Tesserafin.Model.Channels;
using Tesserafin.Model.Querying;

namespace Tesserafin.Server.Core.Library
{
    /// <summary>
    /// Reads the channel items the user views list, and creates none.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A channel plugin with no item yet is left out. <c>ChannelManager</c> creates the item, because that
    /// takes <c>IProviderManager.RefreshItemAsync</c>, and <c>RefreshChannelsScheduledTask</c> does it for
    /// every plugin. Until that task has run, <c>ChannelManager.GetChannelsInternalAsync</c> returns a new
    /// channel and this class does not.
    /// </para>
    /// <para>
    /// Two options of <see cref="ChannelQuery"/> throw <see cref="NotSupportedException"/> instead of being
    /// ignored: <see cref="ChannelQuery.IsFavorite"/> needs <c>IUserDataManager</c>, and
    /// <see cref="ChannelQuery.RefreshLatestChannelItems"/> needs the refresh above. No caller sets them.
    /// </para>
    /// </remarks>
    internal sealed class ChannelCatalog : IChannelCatalog
    {
        private readonly IStandaloneVisibilityService _visibility;
        private readonly IChannel[] _channels;
        private readonly IItemLookupService _itemLookupService;
        private readonly IItemStore _itemStore;
        private readonly IUserManager _userManager;

        /// <summary>
        /// Initializes a new instance of the <see cref="ChannelCatalog"/> class.
        /// </summary>
        /// <param name="channels">The channel plugins (injected directly, as <c>ChannelManager</c> already does).</param>
        /// <param name="itemLookupService">The item lookup service (read side).</param>
        /// <param name="itemStore">The item store (deterministic id generation).</param>
        /// <param name="userManager">The user manager (optional user-scoped filtering).</param>
        /// <param name="visibility">Decides item visibility through the services, never the entity statics.</param>
        public ChannelCatalog(
            IEnumerable<IChannel> channels,
            IItemLookupService itemLookupService,
            IItemStore itemStore,
            IUserManager userManager,
            IStandaloneVisibilityService visibility)
        {
            _visibility = visibility;
            _channels = channels.ToArray();
            _itemLookupService = itemLookupService;
            _itemStore = itemStore;
            _userManager = userManager;
        }

        /// <inheritdoc />
        public Task<QueryResult<Channel>> GetChannelsAsync(ChannelQuery query)
        {
            ArgumentNullException.ThrowIfNull(query);

            if (query.IsFavorite.HasValue)
            {
                throw new NotSupportedException(
                    $"{nameof(ChannelCatalog)} does not support {nameof(ChannelQuery.IsFavorite)}: it has no {nameof(IUserDataManager)}.");
            }

            if (query.RefreshLatestChannelItems)
            {
                throw new NotSupportedException(
                    $"{nameof(ChannelCatalog)} does not support {nameof(ChannelQuery.RefreshLatestChannelItems)}: it only looks items up.");
            }

            var user = query.UserId.IsEmpty()
                ? null
                : _userManager.GetUserById(query.UserId);

            var channels = GetAllChannelEntities()
                .OrderBy(i => i.SortName)
                .ToList();

            if (query.IsRecordingsFolder.HasValue)
            {
                var val = query.IsRecordingsFolder.Value;
                channels = channels.Where(i =>
                {
                    try
                    {
                        return (GetChannelProvider(i) is IHasFolderAttributes hasAttributes
                            && hasAttributes.Attributes.Contains("Recordings", StringComparison.OrdinalIgnoreCase)) == val;
                    }
                    catch
                    {
                        return false;
                    }
                }).ToList();
            }

            if (query.SupportsLatestItems.HasValue)
            {
                var val = query.SupportsLatestItems.Value;
                channels = channels.Where(i =>
                {
                    try
                    {
                        return GetChannelProvider(i) is ISupportsLatestMedia == val;
                    }
                    catch
                    {
                        return false;
                    }
                }).ToList();
            }

            if (query.SupportsMediaDeletion.HasValue)
            {
                var val = query.SupportsMediaDeletion.Value;
                channels = channels.Where(i =>
                {
                    try
                    {
                        return GetChannelProvider(i) is ISupportsDelete == val;
                    }
                    catch
                    {
                        return false;
                    }
                }).ToList();
            }

            if (user is not null)
            {
                var userId = user.Id.ToString("N", CultureInfo.InvariantCulture);
                channels = channels.Where(i =>
                {
                    if (!i.IsVisible(user, false, _visibility))
                    {
                        return false;
                    }

                    try
                    {
                        return GetChannelProvider(i).IsEnabledFor(userId);
                    }
                    catch
                    {
                        return false;
                    }
                }).ToList();
            }

            var all = channels;
            var totalCount = all.Count;

            int startIndex = query.StartIndex ?? 0;
            int count = (query.Limit ?? 0) > 0 ? Math.Min(query.Limit.GetValueOrDefault(), totalCount - startIndex) : totalCount - startIndex;
            all = all.GetRange(startIndex, count);

            return Task.FromResult(new QueryResult<Channel>(
                query.StartIndex,
                totalCount,
                all));
        }

        /// <summary>
        /// Gets the channel plugins in the same order <c>ChannelManager.GetAllChannels</c> uses.
        /// </summary>
        private IEnumerable<IChannel> GetAllChannels()
        {
            return _channels.OrderBy(i => i.Name);
        }

        /// <summary>
        /// Looks up the already-materialized library item for each channel plugin, mirroring
        /// <c>ChannelManager.GetAllChannelEntitiesAsync</c>'s lookup half exactly
        /// (<c>GetInternalChannelId</c> + item lookup by id) but silently omitting a plugin with no
        /// matching item yet instead of materializing it (see type-level remarks: lookup-only by
        /// design, materialization stays <c>ChannelManager</c>'s job).
        /// </summary>
        private IEnumerable<Channel> GetAllChannelEntities()
        {
            foreach (var channel in GetAllChannels())
            {
                var id = GetInternalChannelId(channel.Name);
                var item = _itemLookupService.GetItemById<Channel>(id);

                if (item is not null)
                {
                    yield return item;
                }
            }
        }

        /// <summary>
        /// Computes the deterministic library item id for a channel plugin, identical to
        /// <c>ChannelManager.GetInternalChannelId</c>.
        /// </summary>
        private Guid GetInternalChannelId(string name)
        {
            ArgumentException.ThrowIfNullOrEmpty(name);

            return _itemStore.GetNewItemId("Channel " + name, typeof(Channel));
        }

        /// <summary>
        /// Resolves the channel plugin backing a materialized <see cref="Channel"/> item, identical
        /// to <c>ChannelManager.GetChannelProvider</c>.
        /// </summary>
        private IChannel GetChannelProvider(Channel channel)
        {
            ArgumentNullException.ThrowIfNull(channel);

            var result = GetAllChannels()
                .FirstOrDefault(i => GetInternalChannelId(i.Name).Equals(channel.ChannelId) || string.Equals(i.Name, channel.Name, StringComparison.OrdinalIgnoreCase));

            if (result is null)
            {
                throw new ResourceNotFoundException("No channel provider found for channel " + channel.Name);
            }

            return result;
        }
    }
}
