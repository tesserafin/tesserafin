using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Entities.Movies;
using Tesserafin.Controller.Library;
using Tesserafin.Controller.Playlists;
using Tesserafin.Controller.Providers;
using Tesserafin.Extensions;
using Tesserafin.Model.Configuration;

namespace Tesserafin.Providers.Manager;

/// <summary>Owns sidecar export selection and file watcher coordination.</summary>
/// <param name="options">Effective library options.</param>
/// <param name="writes">Shared filesystem write suppression.</param>
/// <param name="logger">The logger.</param>
public sealed class ItemMetadataExporter(
    ILibraryItemOptions options,
    ILibraryWriteTracker writes,
    ILogger<ItemMetadataExporter> logger) : IItemMetadataExporter
{
    private readonly ILogger<ItemMetadataExporter> _logger = logger;
    private IMetadataSaver[] _savers = [];

    /// <inheritdoc />
    public void AddParts(IEnumerable<IMetadataSaver> savers) => _savers = savers.ToArray();

    /// <inheritdoc />
    public IEnumerable<IMetadataSaver> GetSavers(BaseItem item, LibraryOptions libraryOptions, ItemUpdateType reason, bool includeDisabled)
        => _savers.Where(s => IsEnabled(s, item, libraryOptions, reason, includeDisabled));

    /// <inheritdoc />
    public async Task SaveAsync(BaseItem item, ItemUpdateType updateType, CancellationToken cancellationToken, IEnumerable<string>? selectedSavers = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var libraryOptions = options.GetLibraryOptions(item);
        var savers = selectedSavers is null ? _savers : _savers.Where(i => selectedSavers.Contains(i.Name, StringComparer.OrdinalIgnoreCase));
        var applicableSavers = savers.Where(i => IsEnabled(i, item, libraryOptions, updateType, false)).ToList();
        if (applicableSavers.Count == 0)
        {
            return;
        }

        foreach (var saver in applicableSavers)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _logger.LogDebug("Saving {Item} to {Saver}", (item.Path ?? item.Name).ToSingleLogLine(), saver.Name);

            if (saver is IMetadataFileSaver fileSaver)
            {
                string path;

                try
                {
                    path = fileSaver.GetSavePath(item);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error in {Saver} GetSavePath", saver.Name);
                    continue;
                }

                try
                {
                    writes.Begin(path);
                    await saver.SaveAsync(item, cancellationToken).ConfigureAwait(false);
                    item.DateLastSaved = DateTime.UtcNow;
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error in metadata saver");
                }
                finally
                {
                    _ = writes.CompleteAsync(path);
                }
            }
            else
            {
                try
                {
                    await saver.SaveAsync(item, cancellationToken).ConfigureAwait(false);
                    item.DateLastSaved = DateTime.UtcNow;
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error in metadata saver");
                }
            }
        }
    }

    private bool IsEnabled(IMetadataSaver saver, BaseItem item, LibraryOptions libraryOptions, ItemUpdateType updateType, bool includeDisabled)
    {
        try
        {
            if (!saver.IsEnabledFor(item, updateType))
            {
                return false;
            }

            // The server keeps the collections and the playlists in files of its own.
            if (includeDisabled || libraryOptions.SaveNfo || item is BoxSet or Playlist)
            {
                return true;
            }

            // A file that is there is read again: it gets what a person changed.
            return updateType >= ItemUpdateType.MetadataEdit
                && saver is IMetadataFileSaver fileSaver
                && File.Exists(fileSaver.GetSavePath(item));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error in {Saver}.IsEnabledFor", saver.Name);
            return false;
        }
    }
}
