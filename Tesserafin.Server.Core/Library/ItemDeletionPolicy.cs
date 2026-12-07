using System;
using System.Collections.Generic;
using System.Linq;
using Tesserafin.Controller.Channels;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Entities.Audio;
using Tesserafin.Controller.Entities.Movies;
using Tesserafin.Controller.Library;
using Tesserafin.Controller.LiveTv;
using Tesserafin.Controller.Playlists;
using Tesserafin.Data;
using Tesserafin.Data.Entities;
using Tesserafin.Data.Enums;
using Tesserafin.Model.Entities;

namespace Tesserafin.Server.Core.Library;

/// <summary>The one place that decides whether an item may be deleted.</summary>
/// <param name="channels">The channel manager, asked only about channel items.</param>
/// <param name="recordings">The recordings in progress.</param>
/// <param name="collections">The library resolver, asked only for folder-scoped deletion rights.</param>
public sealed class ItemDeletionPolicy(
    Lazy<IChannelManager> channels,
    ActiveRecordings recordings,
    Lazy<ICollectionFolderResolver> collections) : IItemDeletionPolicy
{
    /// <inheritdoc />
    public bool CanDelete(BaseItem item)
    {
        ArgumentNullException.ThrowIfNull(item);

        switch (item)
        {
            // Structure, by-name and Live TV entries are never deleted as content.
            case UserView or CollectionFolder or AggregateFolder or BasePluginFolder or Channel
                or Genre or MusicGenre or Studio or Person or Year
                or LiveTvChannel or LiveTvProgram:
                return false;
            // A by-name artist is a catalogue entry; an artist folder is content.
            case MusicArtist artist:
                return !artist.IsAccessedByName;
            case Folder { IsRoot: true }:
                return false;
            case Video video when recordings.GetActiveRecordingInfo(video.Path) is not null:
                return false;
            default:
                return item.SourceType == SourceType.Channel
                    ? channels.Value.CanDelete(item)
                    : item.IsFileProtocol;
        }
    }

    /// <inheritdoc />
    public bool CanDelete(BaseItem item, User user, IEnumerable<Folder>? userLibraries = null)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(user);

        if (item is Playlist playlist)
        {
            return user.HasPermission(PermissionKind.IsAdministrator) || user.Id.Equals(playlist.OwnerUserId);
        }

        return CanDelete(item) && IsAuthorized(item, user, userLibraries);
    }

    private bool IsAuthorized(BaseItem item, User user, IEnumerable<Folder>? userLibraries)
    {
        if (item is BoxSet)
        {
            return user.HasPermission(PermissionKind.IsAdministrator) || user.HasPermission(PermissionKind.EnableCollectionManagement);
        }

        if (user.HasPermission(PermissionKind.EnableContentDeletion))
        {
            return true;
        }

        var allowed = user.GetPreferenceValues<Guid>(PreferenceKind.EnableContentDeletionFromFolders);

        if (item.SourceType == SourceType.Channel)
        {
            return allowed.Contains(item.ChannelId);
        }

        var libraries = userLibraries is null
            ? collections.Value.GetCollectionFolders(item)
            : collections.Value.GetCollectionFolders(item, userLibraries);

        return libraries.Any(folder => allowed.Contains(folder.Id));
    }
}
