#pragma warning disable CS1591

using System;
using Tesserafin.Controller.Entities;
using Tesserafin.Data.Enums;
using Tesserafin.Model.Configuration;

namespace Tesserafin.Controller.Library;

/// <summary>Library options and content type policy without a manager dependency.</summary>
public interface ILibraryItemOptions
{
    LibraryOptions GetLibraryOptions(BaseItem item);

    /// <summary>
    /// Tells whether an artist or a person may be looked up in an online source. They are in no library, so one
    /// that holds their media has to use the source.
    /// </summary>
    /// <param name="item">The artist or the person.</param>
    /// <param name="usesSource">Tells whether the options of a type use the source.</param>
    /// <param name="byDefault">The answer for a library without options.</param>
    /// <returns><c>true</c> if a library that holds media of the item uses the source.</returns>
    bool AnyLibraryOfItsMedia(BaseItem item, Func<TypeOptions, bool> usesSource, bool byDefault);

    CollectionType? GetContentType(BaseItem item);

    CollectionType? GetInheritedContentType(BaseItem item);

    CollectionType? GetTopFolderContentType(BaseItem? item);

    CollectionType? GetConfiguredContentType(string path, bool inherit = false);
}
