using System;
using System.Collections.Generic;
using System.Linq;
using Tesserafin.Adoption.Planning;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Library;
using Tesserafin.Data.Enums;
using Tesserafin.Model.Adoption;

namespace Tesserafin.Adoption;

/// <summary>
/// Reads the Tesserafin side of an import: accounts, items and current per-account state.
/// </summary>
internal sealed class LibraryTarget : ITargetStateSource
{
    private const int Chunk = 500;

    private readonly ILibraryManager _libraryManager;
    private readonly IUserManager _userManager;
    private readonly IUserDataManager _userDataManager;

    /// <summary>
    /// Initializes a new instance of the <see cref="LibraryTarget"/> class.
    /// </summary>
    /// <param name="libraryManager">The library manager.</param>
    /// <param name="userManager">The user manager.</param>
    /// <param name="userDataManager">The user data manager.</param>
    public LibraryTarget(ILibraryManager libraryManager, IUserManager userManager, IUserDataManager userDataManager)
    {
        _libraryManager = libraryManager;
        _userManager = userManager;
        _userDataManager = userDataManager;
    }

    /// <summary>
    /// Gets every account.
    /// </summary>
    /// <returns>The accounts.</returns>
    public IReadOnlyList<TargetUser> GetUsers()
        => _userManager.GetUsers().Select(u => new TargetUser(u.Id, u.Username)).ToList();

    /// <summary>
    /// Gets every movie, episode and audio track that has a file.
    /// </summary>
    /// <returns>The items.</returns>
    public IReadOnlyList<TargetItem> GetItems()
    {
        var query = new InternalItemsQuery
        {
            IncludeItemTypes = [BaseItemKind.Movie, BaseItemKind.Episode, BaseItemKind.Audio],
            Recursive = true,
            IsVirtualItem = false
        };
        return _libraryManager.GetItemList(query)
            .Select(i => new TargetItem(
                i.Id,
                i.GetBaseItemKind().ToString(),
                i.Path,
                new Dictionary<string, string>(i.ProviderIds, StringComparer.OrdinalIgnoreCase),
                i.RunTimeTicks))
            .ToList();
    }

    /// <inheritdoc/>
    public IReadOnlyDictionary<Guid, AdoptionUserStateDto> GetStates(Guid userId, IReadOnlyCollection<Guid> itemIds)
    {
        var user = _userManager.GetUserById(userId) ?? throw new InvalidOperationException("The mapped account no longer exists.");
        var result = new Dictionary<Guid, AdoptionUserStateDto>();
        foreach (var chunk in itemIds.Chunk(Chunk))
        {
            var items = _libraryManager.GetItemList(new InternalItemsQuery { ItemIds = chunk });
            foreach (var (itemId, data) in _userDataManager.GetUserDataBatch(items, user))
            {
                result[itemId] = new AdoptionUserStateDto
                {
                    Played = data.Played,
                    PlayCount = data.PlayCount,
                    IsFavorite = data.IsFavorite,
                    PlaybackPositionTicks = data.PlaybackPositionTicks,
                    LastPlayedDate = data.LastPlayedDate is { } date ? DateTime.SpecifyKind(date, DateTimeKind.Utc) : null
                };
            }
        }

        return result;
    }

    /// <summary>
    /// Gets items by id; an id with no item is left out.
    /// </summary>
    /// <remarks>
    /// These are the library's shared instances (<c>ILibraryManager.GetItemById</c>), not
    /// fresh copies: user data written beside the user data manager is reloaded onto the instance
    /// every endpoint reads, or the item's details keep the state from before the import.
    /// </remarks>
    /// <param name="itemIds">The item ids.</param>
    /// <returns>The items by id.</returns>
    public IReadOnlyDictionary<Guid, BaseItem> GetBaseItems(IReadOnlyCollection<Guid> itemIds)
    {
        var result = new Dictionary<Guid, BaseItem>();
        foreach (var id in itemIds.Distinct())
        {
            if (_libraryManager.GetItemById(id) is { } item)
            {
                result[id] = item;
            }
        }

        return result;
    }
}
