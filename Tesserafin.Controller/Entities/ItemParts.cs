using System;

namespace Tesserafin.Controller.Entities
{
    /// <summary>
    /// The parts of an item that are stored apart from it, and that a query can leave out.
    /// </summary>
    [Flags]
    public enum ItemParts
    {
        /// <summary>
        /// No part.
        /// </summary>
        None = 0,

        /// <summary>
        /// The ids of the item at the metadata providers.
        /// </summary>
        ProviderIds = 1,

        /// <summary>
        /// The fields that a refresh must not change.
        /// </summary>
        LockedFields = 2,

        /// <summary>
        /// The kinds of a trailer.
        /// </summary>
        TrailerTypes = 4,

        /// <summary>
        /// The images.
        /// </summary>
        Images = 8,

        /// <summary>
        /// The items that a folder links to.
        /// </summary>
        LinkedChildren = 16
    }
}
