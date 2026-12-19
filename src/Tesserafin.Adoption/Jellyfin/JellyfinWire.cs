using System;
using System.Collections.Generic;

namespace Tesserafin.Adoption.Jellyfin;

/// <summary>
/// The subset of Jellyfin responses the importer reads. Unknown fields are ignored.
/// </summary>
internal static class JellyfinWire
{
    /// <summary>
    /// <c>GET /System/Info/Public</c>.
    /// </summary>
    internal sealed class PublicInfo
    {
        public string? Id { get; set; }

        public string? ServerName { get; set; }

        public string? Version { get; set; }

        public string? ProductName { get; set; }
    }

    /// <summary>
    /// One row of <c>GET /Users</c>.
    /// </summary>
    internal sealed class User
    {
        public string? Id { get; set; }

        public string? Name { get; set; }
    }

    /// <summary>
    /// One row of <c>GET /Library/VirtualFolders</c>.
    /// </summary>
    internal sealed class VirtualFolder
    {
        public string? Name { get; set; }

        public string? CollectionType { get; set; }

        public List<string>? Locations { get; set; }
    }

    /// <summary>
    /// A page of <c>GET /Items</c>.
    /// </summary>
    internal sealed class ItemPage
    {
        public List<Item>? Items { get; set; }

        public int TotalRecordCount { get; set; }
    }

    /// <summary>
    /// One item.
    /// </summary>
    internal sealed class Item
    {
        public string? Id { get; set; }

        public string? Type { get; set; }

        public string? Name { get; set; }

        public string? Path { get; set; }

        public Dictionary<string, string?>? ProviderIds { get; set; }

        public long? RunTimeTicks { get; set; }

        public UserData? UserData { get; set; }
    }

    /// <summary>
    /// The per-user state of an item.
    /// </summary>
    internal sealed class UserData
    {
        public long PlaybackPositionTicks { get; set; }

        public int PlayCount { get; set; }

        public bool IsFavorite { get; set; }

        public bool Played { get; set; }

        public DateTimeOffset? LastPlayedDate { get; set; }
    }
}
