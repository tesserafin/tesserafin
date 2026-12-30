#pragma warning disable CS1591

using Tesserafin.Controller.Entities;
using Tesserafin.Data.Enums;
using Tesserafin.Model.Configuration;

namespace Tesserafin.Controller.Library;

/// <summary>Library options and content type policy without a manager dependency.</summary>
public interface ILibraryItemOptions
{
    LibraryOptions GetLibraryOptions(BaseItem item);

    /// <summary>
    /// Tells whether an item may be looked up online. An artist or a person is in no library: one that holds
    /// their media has to use the online sources.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <returns><c>true</c> if the item may be looked up online.</returns>
    bool MayGoOnline(BaseItem item);

    CollectionType? GetContentType(BaseItem item);

    CollectionType? GetInheritedContentType(BaseItem item);

    CollectionType? GetTopFolderContentType(BaseItem? item);

    CollectionType? GetConfiguredContentType(string path, bool inherit = false);
}
