using System;
using System.IO;
using System.Threading;
using Microsoft.Extensions.Logging;
using Tesserafin.Controller.Configuration;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Library;
using Tesserafin.Model.IO;

namespace Tesserafin.Server.Core.Library
{
    /// <summary>
    /// Owns the folder that holds the user views: creates it once and keeps it for the life of the server.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The folder is looked up by id. When the repository does not have it, it is built here with the values
    /// the resolver pipeline would give a plain directory, since the constructor graph of that pipeline
    /// reaches this class. It is never saved.
    /// </para>
    /// <para>
    /// One inherited oddity is kept: the id of a folder built here is computed with <c>typeof(Folder)</c>,
    /// while the lookup uses <c>typeof(UserRootFolder)</c>.
    /// </para>
    /// <para>
    /// The cached folder is never invalidated. When the data directory has moved, only its <c>Path</c> is
    /// corrected.
    /// </para>
    /// </remarks>
    internal sealed class UserRootFolderProvider : IUserRootFolderProvider
    {
        private readonly IItemReadServices _readServices;
        private readonly IServerConfigurationManager _configurationManager;
        private readonly IFileSystem _fileSystem;
        private readonly IItemStore _itemStore;
        private readonly IItemLookupService _itemLookupService;
        private readonly ILogger<UserRootFolderProvider> _logger;

        private readonly Lock _userRootFolderSyncLock = new();

        private volatile UserRootFolder? _userRootFolder;

        /// <summary>
        /// Initializes a new instance of the <see cref="UserRootFolderProvider"/> class.
        /// </summary>
        /// <param name="configurationManager">The server configuration manager (path + metadata configuration).</param>
        /// <param name="fileSystem">The file system.</param>
        /// <param name="itemStore">The item store (id generation only).</param>
        /// <param name="itemLookupService">The item lookup service.</param>
        /// <param name="logger">The logger.</param>
        /// <param name="readServices">The catalogue reads attached to a root folder created before it is first saved.</param>
        public UserRootFolderProvider(
            IServerConfigurationManager configurationManager,
            IFileSystem fileSystem,
            IItemStore itemStore,
            IItemLookupService itemLookupService,
            ILogger<UserRootFolderProvider> logger,
            IItemReadServices readServices)
        {
            _readServices = readServices;
            _configurationManager = configurationManager;
            _fileSystem = fileSystem;
            _itemStore = itemStore;
            _itemLookupService = itemLookupService;
            _logger = logger;
        }

        /// <inheritdoc />
        public Folder GetUserRootFolder()
        {
            if (_userRootFolder is null)
            {
                lock (_userRootFolderSyncLock)
                {
                    if (_userRootFolder is null)
                    {
                        var userRootPath = _configurationManager.ApplicationPaths.DefaultUserViewsPath;

                        _logger.LogDebug("Creating userRootPath at {Path}", userRootPath);
                        Directory.CreateDirectory(userRootPath);

                        var newItemId = _itemStore.GetNewItemId(userRootPath, typeof(UserRootFolder));
                        UserRootFolder? tmpItem = null;
                        try
                        {
                            tmpItem = _itemLookupService.GetItemById(newItemId) as UserRootFolder;
                        }
                        catch (Exception ex)
                        {
                            _logger.LogError(ex, "Error creating UserRootFolder {Path}", newItemId);
                        }

                        if (tmpItem is null)
                        {
                            _logger.LogDebug("Creating new userRootFolder with DeepCopy");
                            tmpItem = ResolveUserRootFolder(userRootPath);
                        }

                        tmpItem.ReadServices ??= _readServices;

                        // In case program data folder was moved
                        if (!string.Equals(tmpItem.Path, userRootPath, StringComparison.Ordinal))
                        {
                            _logger.LogInformation("Resetting user root folder path to {0}", userRootPath);
                            tmpItem.Path = userRootPath;
                        }

                        _userRootFolder = tmpItem;
                        _logger.LogDebug("Setting userRootFolder: {Folder}", _userRootFolder);
                    }
                }
            }

            return _userRootFolder;
        }

        /// <summary>
        /// Reproduces the deterministic, bounded subset of
        /// <c>LibraryManager.ResolvePath(fileInfo).DeepCopy&lt;Folder, UserRootFolder&gt;()</c>
        /// actually exercised when resolving <paramref name="userRootPath"/> - see the type-level
        /// remarks for the full trace and the accepted deviation.
        /// </summary>
        /// <param name="userRootPath">The (already-created) user root directory path.</param>
        /// <returns>The resolved <see cref="UserRootFolder"/>, never persisted (matches historical behavior).</returns>
        private UserRootFolder ResolveUserRootFolder(string userRootPath)
        {
            var directoryInfo = _fileSystem.GetDirectoryInfo(userRootPath);

            // FolderResolver.Resolve(args) -> new Folder() (ResolverPriority.Last; the only resolver
            // that ever claims an internal, non-media directory like this one).
            var folder = new Folder { ReadServices = _readServices };

            // GenericFolderResolver<Folder>.SetInitialItemValues: item.IsRoot = args.Parent is null.
            // The historical call site (LibraryManager.cs:1198) never passes a parent.
            folder.IsRoot = true;

            // ResolverHelper.SetInitialItemValues(item, args, fileSystem, libraryManager), in order:
            folder.Path = userRootPath;

            // NB: computed with typeof(Folder), not typeof(UserRootFolder) - item.GetType() at this
            // point in the historical code is still the intermediate Folder, before the outer
            // DeepCopy<Folder, UserRootFolder>() call. Preserved verbatim - see type remarks.
            folder.Id = _itemStore.GetNewItemId(folder.Path, typeof(Folder));

            // EnsureName: item.Name is empty, args.FileInfo.IsDirectory is true -> fileInfo.Name.
            folder.Name = directoryInfo.Name;

            // item.Path never contains "[dontfetchmeta]" here, and item.GetParents() is empty (no
            // parent was ever set on this freshly-constructed item) - both historical disjuncts are
            // false for this path, so this always evaluates to false. Spelled out rather than
            // hardcoded so a future change to the historical shape (e.g. a parent being set) is easy
            // to notice against this comment.
            folder.IsLocked = folder.Path.Contains("[dontfetchmeta]", StringComparison.OrdinalIgnoreCase);

            // EnsureDates: args.Path == item.Path here (resolver never changes the path), so
            // SetDateCreated(item, args.FileInfo) - i.e. from the directory's own file-system metadata.
            var metadataConfiguration = _configurationManager.GetMetadataConfiguration();
            if (metadataConfiguration.UseFileCreationTimeForDateAdded)
            {
                var creationTimeUtc = directoryInfo.CreationTimeUtc;
                folder.DateCreated = creationTimeUtc == DateTime.MinValue ? DateTime.UtcNow : creationTimeUtc;
            }
            else
            {
                folder.DateCreated = DateTime.UtcNow;
            }

            folder.DateModified = directoryInfo.LastWriteTimeUtc;

            return folder.DeepCopy<Folder, UserRootFolder>();
        }
    }
}
