using System;
using Microsoft.Extensions.Logging;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Entities.Movies;
using Tesserafin.Controller.Entities.TV;
using Tesserafin.Controller.Library;
using Tesserafin.Model.Entities;

namespace Tesserafin.Controller.Providers;

/// <summary>
/// Normalises an item's own metadata before the metadata providers run: values that can be read from
/// its name, path or store folder, and pending changes the item recorded since its last refresh.
/// </summary>
public static class ItemMetadataPreparation
{
    /// <summary>Normalises the item's metadata before the providers run.</summary>
    /// <param name="item">The item.</param>
    /// <param name="replaceAllMetadata">Whether all metadata is being replaced.</param>
    /// <param name="services">The file system, application paths, naming service and logger of the refresh.</param>
    /// <returns><c>true</c> when the item changed.</returns>
    public static bool Prepare(BaseItem item, bool replaceAllMetadata, MetadataRefreshServices services)
    {
        ArgumentNullException.ThrowIfNull(item);

        // The roots cache their children; a refresh reads them again.
        switch (item)
        {
            case AggregateFolder aggregate:
                aggregate.ClearCache();
                break;
            case UserRootFolder userRoot:
                userRoot.ClearCache();
                break;
        }

        var hasChanges = false;

        if (string.IsNullOrEmpty(item.Name) && !string.IsNullOrEmpty(item.Path))
        {
            item.Name = System.IO.Path.GetFileNameWithoutExtension(item.Path);
            hasChanges = true;
        }

        // A by-name item follows its store folder when that folder moved.
        var rebasedPath = ItemRefreshCheck.GetRebasedByNamePath(item, services.FileSystem, services.ApplicationPaths);
        if (rebasedPath is not null && !string.Equals(item.Path, rebasedPath, StringComparison.Ordinal))
        {
            item.Path = rebasedPath;
            hasChanges = true;
        }

        switch (item)
        {
            case Movie or MusicVideo or Trailer:
                hasChanges |= FillProductionYear(item, services.ItemNamingService, fromFolderName: !item.IsInMixedFolder);
                break;
            case Series:
                hasChanges |= FillProductionYear(item, services.ItemNamingService, fromFolderName: false);
                break;
            case Episode episode:
                hasChanges |= FillEpisodeNumbers(episode, replaceAllMetadata, services);
                break;
            case UserRootFolder when string.Equals("default", item.Name, StringComparison.OrdinalIgnoreCase):
                item.Name = "Media Folders";
                hasChanges = true;
                break;
            case AggregateFolder aggregate:
                hasChanges |= aggregate.PhysicalLocationsChanged;
                aggregate.PhysicalLocationsChanged = false;
                break;
        }

        return hasChanges;
    }

    /// <summary>Normalises a season's metadata and infers a missing season number from its path.</summary>
    /// <param name="season">The season.</param>
    /// <param name="replaceAllMetadata">Whether all metadata is being replaced.</param>
    /// <param name="services">The file system, application paths, naming service and logger of the refresh.</param>
    /// <param name="lookup">Finds the season's parent, whose folder the season number is read against.</param>
    /// <returns><c>true</c> when the season changed.</returns>
    public static bool PrepareSeason(Season season, bool replaceAllMetadata, MetadataRefreshServices services, IItemLookupService lookup)
    {
        ArgumentNullException.ThrowIfNull(season);

        var hasChanges = Prepare(season, replaceAllMetadata, services);
        if (season.IndexNumber.HasValue || string.IsNullOrEmpty(season.Path))
        {
            return hasChanges;
        }

        var parentPath = season.GetParent(lookup)?.ContainingFolderPath;
        season.IndexNumber = services.ItemNamingService.GetSeasonNumberFromPath(season.Path, parentPath);
        return hasChanges || season.IndexNumber.HasValue;
    }

    /// <summary>Takes a missing production year from the item's name, then from its folder's name.</summary>
    private static bool FillProductionYear(BaseItem item, IItemNamingService naming, bool fromFolderName)
    {
        if (item.ProductionYear.HasValue)
        {
            return false;
        }

        var year = naming.ParseName(item.Name).Year;
        if (!year.HasValue && fromFolderName)
        {
            year = naming.ParseName(System.IO.Path.GetFileName(item.ContainingFolderPath)).Year;
        }

        if (!year.HasValue)
        {
            return false;
        }

        item.ProductionYear = year;
        return true;
    }

    /// <summary>Fills missing episode numbers from the path of an unlocked library or Live TV episode.</summary>
    private static bool FillEpisodeNumbers(Episode episode, bool replaceAllMetadata, MetadataRefreshServices services)
    {
        if (episode.IsLocked || episode.SourceType is not (SourceType.Library or SourceType.LiveTV))
        {
            return false;
        }

        try
        {
            return services.ItemNamingService.FillMissingEpisodeNumbersFromPath(episode, replaceAllMetadata);
        }
        catch (Exception ex)
        {
            services.Logger.LogError(ex, "Error in FillMissingEpisodeNumbersFromPath. Episode: {Episode}", episode.Path ?? episode.Name ?? episode.Id.ToString());
            return false;
        }
    }
}
