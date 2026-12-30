using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Tesserafin.Controller;
using Tesserafin.Controller.Configuration;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Library;
using Tesserafin.Extensions;
using Tesserafin.Extensions.Json;
using Tesserafin.Model.Configuration;
using Tesserafin.Model.Dto;
using Tesserafin.Model.Entities;
using Tesserafin.Model.IO;

namespace Tesserafin.Server.Core.Library;

/// <summary>One mutation boundary for library definitions; all filesystem checks run under scan admission.</summary>
internal sealed class LibraryStructureCommands : ILibraryStructureCommands
{
    private const string ShortcutFileExtension = ".mblink";
    private readonly IServerConfigurationManager _configurationManager;
    private readonly IFileSystem _fileSystem;
    private readonly IServerApplicationHost _appHost;
    private readonly ILibraryScanCoordinator _scans;
    private readonly IItemLookupService _items;
    private readonly ILibraryOptionsStore _libraryOptions;
    private readonly ILogger<LibraryStructureCommands> _logger;

    public LibraryStructureCommands(IServerConfigurationManager configurationManager, IFileSystem fileSystem, IServerApplicationHost appHost, ILibraryScanCoordinator scans, IItemLookupService items, ILibraryOptionsStore libraryOptions, ILogger<LibraryStructureCommands> logger)
    {
        _libraryOptions = libraryOptions;
        _configurationManager = configurationManager;
        _fileSystem = fileSystem;
        _appHost = appHost;
        _scans = scans;
        _items = items;
        _logger = logger;
    }

    private string Root => _configurationManager.ApplicationPaths.DefaultUserViewsPath;

    private Task ChangeAsync(Action change, bool refreshLibrary, bool removeRoot, CancellationToken cancellationToken)
        => _scans.ApplyLibraryChangeAsync(
            () =>
            {
                try
                {
                    change();
                }
                finally
                {
                    _libraryOptions.Invalidate();
                }
            },
            refreshLibrary,
            removeRoot,
            cancellationToken);

    public Task AddVirtualFolderAsync(string name, CollectionTypeOptions? collectionType, LibraryOptions options, bool refreshLibrary, CancellationToken cancellationToken)
        => ChangeAsync(
            () =>
            {
                ArgumentException.ThrowIfNullOrWhiteSpace(name);
                ArgumentNullException.ThrowIfNull(options);
                VirtualFolderPath.Resolve(Root, name.Trim());
                var originalName = _fileSystem.GetValidFilename(name.Trim());
                var selectedName = originalName;
                var path = VirtualFolderPath.Resolve(Root, selectedName);
                var suffix = 1;
                while (Directory.Exists(path) || File.Exists(path))
                {
                    selectedName = originalName + (++suffix).ToString(CultureInfo.InvariantCulture);
                    path = VirtualFolderPath.Resolve(Root, selectedName);
                }

                foreach (var source in options.PathInfos)
                {
                    ValidateSource(source);
                }

                Directory.CreateDirectory(path);
                if (collectionType is not null)
                {
                    FileHelper.CreateEmpty(Path.Combine(path, collectionType.ToString()!.ToLowerInvariant() + ".collection"));
                }

                _libraryOptions.Save(path, options);
                foreach (var source in options.PathInfos)
                {
                    CreateShortcut(path, source);
                }
            },
            refreshLibrary,
            false,
            cancellationToken);

    public Task RemoveVirtualFolderAsync(string name, bool refreshLibrary, CancellationToken cancellationToken)
        => ChangeAsync(() => Directory.Delete(ExistingLibrary(name), true), refreshLibrary, true, cancellationToken);

    public async Task<LibraryRenameResult> RenameVirtualFolderAsync(string name, string newName, bool refreshLibrary, CancellationToken cancellationToken)
    {
        var result = LibraryRenameResult.Renamed;
        await ChangeAsync(
            () =>
            {
                var current = VirtualFolderPath.Resolve(Root, name);
                var destination = VirtualFolderPath.Resolve(Root, newName);
                if (!Directory.Exists(current))
                {
                    result = LibraryRenameResult.NotFound;
                    return;
                }

                var caseOnly = _fileSystem.AreEqual(current, destination);
                if (!caseOnly && (Directory.Exists(destination) || File.Exists(destination)))
                {
                    result = LibraryRenameResult.Conflict;
                    return;
                }

                if (caseOnly)
                {
                    var temporary = VirtualFolderPath.Resolve(Root, Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
                    Directory.Move(current, temporary);
                    try
                    {
                        Directory.Move(temporary, destination);
                    }
                    catch
                    {
                        // The source definition remains recoverable even if restoration itself fails.
                        try
                        {
                            Directory.Move(temporary, current);
                        }
                        catch (Exception cleanup)
                        {
                            _logger.LogError(cleanup, "Error restoring library definition after rename failure");
                        }

                        throw;
                    }
                }
                else
                {
                    Directory.Move(current, destination);
                }
            },
            refreshLibrary,
            true,
            cancellationToken).ConfigureAwait(false);
        return result;
    }

    public Task RemoveMediaPathAsync(string name, string path, bool refreshLibrary, CancellationToken cancellationToken)
        => ChangeAsync(() => RemoveMediaPath(name, path), refreshLibrary, true, cancellationToken);

    public async Task<bool> UpdateLibraryOptionsAsync(Guid id, LibraryOptions options, CancellationToken cancellationToken)
    {
        var found = false;
        var foldersChanged = false;
        await ChangeAsync(
            () =>
            {
                ArgumentNullException.ThrowIfNull(options);
                if (_items.GetItemById(id) is not CollectionFolder item || !Directory.Exists(item.Path))
                {
                    return;
                }

                // Resolve by name as well: an item id never permits writing outside the library root.
                var library = ExistingLibrary(Path.GetFileName(item.Path));
                if (!_fileSystem.AreEqual(Path.GetFullPath(item.Path), library))
                {
                    throw new ArgumentException("The item is not a library definition.");
                }

                var folders = LibraryPathReader.ReadLocations(library, _fileSystem, _appHost, _logger);
                if (folders.Length > 0 && options.PathInfos.Length == 0)
                {
                    // Options without their folders would empty the library. Removing the library is another request.
                    throw new ArgumentException("A library keeps at least one folder.");
                }

                var added = options.PathInfos.Where(source => !folders.Contains(source.Path, StringComparer.Ordinal)).ToArray();
                foreach (var source in added)
                {
                    ValidateSource(source);
                }

                foreach (var source in added)
                {
                    CreateShortcut(library, source);
                }

                _libraryOptions.Save(library, options);
                var removed = folders.Except(options.PathInfos.Select(source => source.Path), StringComparer.Ordinal).ToArray();
                foreach (var path in removed)
                {
                    DeleteShortcut(library, path);
                }

                foldersChanged = added.Length > 0 || removed.Length > 0;
                found = true;
            },
            false,
            true,
            cancellationToken).ConfigureAwait(false);
        if (foldersChanged)
        {
            _scans.RequestScan();
        }

        return found;
    }

    private string ExistingLibrary(string name)
    {
        var path = VirtualFolderPath.Resolve(Root, name);
        if (!Directory.Exists(path))
        {
            throw new FileNotFoundException("The media collection does not exist.");
        }

        return path;
    }

    private static void ValidateSource(MediaPathInfo source)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(source.Path);
        if (!Directory.Exists(source.Path))
        {
            throw new FileNotFoundException("The media path does not exist.");
        }
    }

    private static LibraryOptions Clone(LibraryOptions options)
        => JsonSerializer.Deserialize<LibraryOptions>(JsonSerializer.SerializeToUtf8Bytes(options, JsonDefaults.Options), JsonDefaults.Options)!;

    private void RemoveContentTypeOverrides(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new ArgumentNullException(nameof(path));
        }

        List<NameValuePair>? removeList = null;

        foreach (var contentType in _configurationManager.Configuration.ContentTypes)
        {
            if (string.IsNullOrWhiteSpace(contentType.Name)
                || _fileSystem.AreEqual(path, contentType.Name)
                || _fileSystem.ContainsSubPath(path, contentType.Name))
            {
                (removeList ??= new()).Add(contentType);
            }
        }

        if (removeList is not null)
        {
            _configurationManager.Configuration.ContentTypes = _configurationManager.Configuration.ContentTypes
                .Except(removeList)
                .ToArray();

            _configurationManager.SaveConfiguration();
        }
    }

    private void RemoveMediaPath(string virtualFolderName, string mediaPath)
    {
        ArgumentException.ThrowIfNullOrEmpty(mediaPath);

        var library = ExistingLibrary(virtualFolderName);
        DeleteShortcut(library, mediaPath);

        var options = Clone(_libraryOptions.Get(library));
        options.PathInfos = options.PathInfos.Where(i => !string.Equals(i.Path, mediaPath, StringComparison.Ordinal)).ToArray();
        _libraryOptions.Save(library, options);
    }

    private void DeleteShortcut(string library, string mediaPath)
    {
        var shortcut = _fileSystem.GetFilePaths(library, true)
            .Where(i => Path.GetExtension(i.AsSpan()).Equals(ShortcutFileExtension, StringComparison.OrdinalIgnoreCase))
            .FirstOrDefault(f => _appHost.ExpandVirtualPath(_fileSystem.ResolveShortcut(f)).Equals(mediaPath, StringComparison.Ordinal));
        if (shortcut is not null)
        {
            _fileSystem.DeleteFile(shortcut);
        }
    }

    private void CreateShortcut(string virtualFolderPath, MediaPathInfo pathInfo)
    {
        var path = pathInfo.Path;

        var shortcutFilename = Path.GetFileNameWithoutExtension(path);

        // The shortcut's leaf name is derived from the caller-supplied media path.
        // GetFileNameWithoutExtension drops any directory structure, but dropping structure
        // is not the same as guaranteeing containment, so the result is resolved through the
        // same rule the virtual folder root uses. The link is then provably a direct child of
        // this library, whatever the media path looked like.
        var lnk = VirtualFolderPath.Resolve(virtualFolderPath, shortcutFilename + ShortcutFileExtension);

        while (File.Exists(lnk))
        {
            shortcutFilename += "1";
            lnk = VirtualFolderPath.Resolve(virtualFolderPath, shortcutFilename + ShortcutFileExtension);
        }

        _fileSystem.CreateShortcut(lnk, _appHost.ReverseVirtualPath(path));
        RemoveContentTypeOverrides(path);
    }
}
