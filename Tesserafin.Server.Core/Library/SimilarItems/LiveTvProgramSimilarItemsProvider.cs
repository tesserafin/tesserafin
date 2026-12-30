using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Tesserafin.Controller.Dto;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Library;
using Tesserafin.Controller.LiveTv;
using Tesserafin.Data.Enums;

namespace Tesserafin.Server.Core.Library.SimilarItems;

/// <summary>
/// Provides similar items for Live TV programs.
/// </summary>
public class LiveTvProgramSimilarItemsProvider : ILocalSimilarItemsProvider<LiveTvProgram>
{
    private readonly ILibraryManager _libraryManager;

    /// <summary>
    /// Initializes a new instance of the <see cref="LiveTvProgramSimilarItemsProvider"/> class.
    /// </summary>
    /// <param name="libraryManager">The library manager.</param>
    public LiveTvProgramSimilarItemsProvider(
        ILibraryManager libraryManager)
    {
        _libraryManager = libraryManager;
    }

    /// <inheritdoc/>
    public string Name => "Local Genre/Tag";

    /// <inheritdoc/>
    public Task<IReadOnlyList<BaseItem>> GetSimilarItemsAsync(LiveTvProgram item, SimilarItemsQuery query, CancellationToken cancellationToken)
    {
        BaseItemKind[] includeItemTypes;
        bool enableGroupByMetadataKey;
        bool enableTotalRecordCount;

        if (item.IsMovie)
        {
            // Movie-like program
            includeItemTypes = [BaseItemKind.Movie, BaseItemKind.Trailer, BaseItemKind.LiveTvProgram];
            enableGroupByMetadataKey = true;
            enableTotalRecordCount = false;
        }
        else if (item.IsSeries)
        {
            // Series-like program
            includeItemTypes = [BaseItemKind.Series];
            enableGroupByMetadataKey = false;
            enableTotalRecordCount = true;
        }
        else
        {
            // Default - match same type
            includeItemTypes = [item.GetBaseItemKind()];
            enableGroupByMetadataKey = false;
            enableTotalRecordCount = true;
        }

        var internalQuery = new InternalItemsQuery(query.User)
        {
            Genres = item.Genres,
            Tags = item.Tags,
            Limit = query.Limit,
            DtoOptions = query.DtoOptions ?? new DtoOptions(),
            ExcludeItemIds = [.. query.ExcludeItemIds],
            IncludeItemTypes = includeItemTypes,
            EnableGroupByMetadataKey = enableGroupByMetadataKey,
            EnableTotalRecordCount = enableTotalRecordCount,
            OrderBy = [(ItemSortBy.Random, SortOrder.Ascending)]
        };

        return Task.FromResult(_libraryManager.GetItemList(internalQuery));
    }
}
