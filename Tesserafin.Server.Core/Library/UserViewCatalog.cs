using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Tesserafin.Controller.Channels;
using Tesserafin.Controller.Configuration;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Library;
using Tesserafin.Controller.LiveTv;
using Tesserafin.Controller.Sorting;
using Tesserafin.Data;
using Tesserafin.Data.Entities;
using Tesserafin.Data.Enums;
using Tesserafin.Extensions;
using Tesserafin.Model.Channels;
using Tesserafin.Model.Globalization;
using Tesserafin.Model.Library;

namespace Tesserafin.Server.Core.Library
{
    /// <summary>
    /// Builds the list of views of a user's home.
    /// </summary>
    /// <remarks>
    /// Its constructor takes neither <c>ILibraryManager</c>, <c>IUserViewManager</c>, <c>IChannelManager</c>,
    /// <c>ILiveTvManager</c> nor <c>IItemQueryService</c>, plain or <see cref="Lazy{T}"/>, because their
    /// queries are scoped with this list. <c>UserViewCatalogTests.DiWiring_...</c> checks it.
    /// </remarks>
    internal sealed class UserViewCatalog : IUserViewCatalog
    {
        private readonly IStandaloneVisibilityService _visibility;
        private readonly IUserRootFolderProvider _userRootFolderProvider;
        private readonly IUserViewFactory _userViewFactory;
        private readonly IChannelCatalog _channelCatalog;
        private readonly ILiveTvPresenceProvider _liveTvPresenceProvider;
        private readonly IItemSortService _itemSortService;
        private readonly IServerConfigurationManager _config;
        private readonly ILocalizationManager _localizationManager;
        private readonly IVisibleContentProbe _visibleContentProbe;

        /// <summary>
        /// Initializes a new instance of the <see cref="UserViewCatalog"/> class.
        /// </summary>
        /// <param name="userRootFolderProvider">The root folder of the user views, and its children.</param>
        /// <param name="userViewFactory">Creates the named and shadow views.</param>
        /// <param name="channelCatalog">The channels to list.</param>
        /// <param name="liveTvPresenceProvider">Whether the user has Live TV, and its folder.</param>
        /// <param name="itemSortService">The item sort service.</param>
        /// <param name="config">The server configuration manager (<c>EnableFolderView</c>).</param>
        /// <param name="localizationManager">The localization manager (view labels).</param>
        /// <param name="visibleContentProbe">The playlist/boxset visible-content probe.</param>
        /// <param name="visibility">Decides item visibility through the services, never the entity statics.</param>
        public UserViewCatalog(
            IUserRootFolderProvider userRootFolderProvider,
            IUserViewFactory userViewFactory,
            IChannelCatalog channelCatalog,
            ILiveTvPresenceProvider liveTvPresenceProvider,
            IItemSortService itemSortService,
            IServerConfigurationManager config,
            ILocalizationManager localizationManager,
            IVisibleContentProbe visibleContentProbe,
            IStandaloneVisibilityService visibility)
        {
            _visibility = visibility;
            _userRootFolderProvider = userRootFolderProvider;
            _userViewFactory = userViewFactory;
            _channelCatalog = channelCatalog;
            _liveTvPresenceProvider = liveTvPresenceProvider;
            _itemSortService = itemSortService;
            _config = config;
            _localizationManager = localizationManager;
            _visibleContentProbe = visibleContentProbe;
        }

        /// <inheritdoc />
        public Folder[] GetUserViews(UserViewQuery query)
        {
            var user = query.User;

            var folders = _userRootFolderProvider.GetUserRootFolder()
                .GetChildren(user, true, new InternalItemsQuery(user) { Visibility = _visibility }, _itemSortService)
                .OfType<Folder>()
                .ToList();

            var groupedFolders = new List<ICollectionFolder>();
            var list = new List<Folder>();

            foreach (var folder in folders)
            {
                var collectionFolder = folder as ICollectionFolder;
                var folderViewType = collectionFolder?.CollectionType;

                // Playlist and BoxSet libraries require special handling because the folder only references linked items
                if ((folderViewType == CollectionType.playlists || folderViewType == CollectionType.boxsets)
                    && !_visibleContentProbe.HasVisibleContent(folder, user))
                {
                    continue;
                }

                if (UserView.IsUserSpecific(folder))
                {
                    list.Add(_userViewFactory.GetNamedView(user, folder.Name, folder.Id, folderViewType, null!));
                    continue;
                }

                if (collectionFolder is not null && UserView.IsEligibleForGrouping(folder) && user.IsFolderGrouped(folder.Id))
                {
                    groupedFolders.Add(collectionFolder);
                    continue;
                }

                if (query.PresetViews.Contains(folderViewType))
                {
                    list.Add(GetUserView(folder, folderViewType, string.Empty));
                }
                else
                {
                    list.Add(folder);
                }
            }

            foreach (var viewType in new[] { CollectionType.movies, CollectionType.tvshows })
            {
                var parents = groupedFolders.Where(i => i.CollectionType == viewType || i.CollectionType is null)
                    .ToList();

                if (parents.Count > 0)
                {
                    var localizationKey = viewType == CollectionType.tvshows
                        ? "TvShows"
                        : "Movies";

                    list.Add(GetUserView(parents, viewType, localizationKey, string.Empty, user, query.PresetViews));
                }
            }

            if (_config.Configuration.EnableFolderView)
            {
                var name = _localizationManager.GetServerLocalizedString("Folders");
                list.Add(_userViewFactory.GetNamedView(name, CollectionType.folders, string.Empty));
            }

            if (query.IncludeExternalContent)
            {
                var channelResult = _channelCatalog.GetChannelsAsync(new ChannelQuery
                {
                    UserId = user.Id
                }).GetAwaiter().GetResult();

                var channels = channelResult.Items;

                list.AddRange(channels);

                if (_liveTvPresenceProvider.GetEnabledUsers().Select(i => i.Id).Contains(user.Id))
                {
                    list.Add(_liveTvPresenceProvider.GetLiveTvFolder(CancellationToken.None));
                }
            }

            if (!query.IncludeHidden)
            {
                list = list.Where(i => !user.GetPreferenceValues<Guid>(PreferenceKind.MyMediaExcludes).Contains(i.Id)).ToList();
            }

            var sorted = _itemSortService.Sort(list, user, [ItemSortBy.SortName], SortOrder.Ascending).ToList();
            var orders = user.GetPreferenceValues<Guid>(PreferenceKind.OrderedViews);

            return list
                .OrderBy(i =>
                {
                    var index = Array.IndexOf(orders, i.Id);
                    if (index == -1
                        && i is UserView view
                        && !view.DisplayParentId.IsEmpty())
                    {
                        index = Array.IndexOf(orders, view.DisplayParentId);
                    }

                    return index == -1 ? int.MaxValue : index;
                })
                .ThenBy(sorted.IndexOf)
                .ThenBy(i => i.SortName)
                .ToArray();
        }

        /// <summary>
        /// Mirrors <c>UserViewManager</c>'s private <c>GetUserView(List&lt;ICollectionFolder&gt;, ...)</c>
        /// grouping helper.
        /// </summary>
        private Folder GetUserView(
            List<ICollectionFolder> parents,
            CollectionType? viewType,
            string localizationKey,
            string sortName,
            User user,
            CollectionType?[] presetViews)
        {
            if (parents.Count == 1 && parents.All(i => i.CollectionType == viewType))
            {
                if (!presetViews.Contains(viewType))
                {
                    return (Folder)parents[0];
                }

                return GetUserView((Folder)parents[0], viewType, string.Empty);
            }

            var name = _localizationManager.GetServerLocalizedString(localizationKey);
            return _userViewFactory.GetNamedView(user, name, viewType, sortName);
        }

        /// <summary>
        /// Mirrors <c>UserViewManager</c>'s public shadow-view <c>GetUserView(Folder, ...)</c>
        /// overload - out of scope on <see cref="IUserViewCatalog"/> itself (PR109 covers only
        /// <c>GetUserViews</c>), kept private here purely as an internal helper for
        /// <see cref="GetUserViews"/>.
        /// </summary>
        private UserView GetUserView(Folder parent, CollectionType? viewType, string sortName)
        {
            return _userViewFactory.GetShadowView(parent, viewType, sortName);
        }
    }
}
