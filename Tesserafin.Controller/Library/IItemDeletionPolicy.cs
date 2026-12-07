using System.Collections.Generic;
using Tesserafin.Controller.Entities;
using Tesserafin.Data.Entities;

namespace Tesserafin.Controller.Library;

/// <summary>Decides whether an item may be deleted, by anyone and by a given user.</summary>
public interface IItemDeletionPolicy
{
    /// <summary>
    /// Gets whether the item's kind and source allow deletion at all: a local file or folder, or a
    /// channel item its channel lets go. Libraries, views, by-name items, Live TV entries, the root
    /// and a recording still being written are never deletable.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <returns><c>true</c> when the item can be deleted.</returns>
    bool CanDelete(BaseItem item);

    /// <summary>
    /// Gets whether <paramref name="user"/> may delete the item: the item must be deletable and the
    /// user authorised for it. A playlist is the exception: its owner or an administrator may always
    /// delete it.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <param name="user">The user.</param>
    /// <param name="userLibraries">The user's root children, when the caller already holds them; otherwise the libraries are resolved.</param>
    /// <returns><c>true</c> when the user may delete the item.</returns>
    bool CanDelete(BaseItem item, User user, IEnumerable<Folder>? userLibraries = null);
}
