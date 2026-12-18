using System;
using System.Collections.Generic;
using Tesserafin.Model.Adoption;

namespace Tesserafin.Adoption.Planning;

/// <summary>
/// Reads the current Tesserafin state of one account for a set of items.
/// </summary>
internal interface ITargetStateSource
{
    /// <summary>
    /// Gets the current state of each item that has one. Items without a row are absent.
    /// </summary>
    /// <param name="userId">The account.</param>
    /// <param name="itemIds">The items.</param>
    /// <returns>The states, by item id.</returns>
    IReadOnlyDictionary<Guid, AdoptionUserStateDto> GetStates(Guid userId, IReadOnlyCollection<Guid> itemIds);
}
