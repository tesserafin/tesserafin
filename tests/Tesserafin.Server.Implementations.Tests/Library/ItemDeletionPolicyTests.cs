using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Moq;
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
using Tesserafin.Model.LiveTv;
using Tesserafin.Server.Core.Library;
using Xunit;

namespace Tesserafin.Server.Implementations.Tests.Library;

public sealed class ItemDeletionPolicyTests
{
    private readonly Mock<IChannelManager> _channels = new(MockBehavior.Strict);
    private readonly ActiveRecordings _recordings = new();
    private readonly Mock<ICollectionFolderResolver> _collections = new(MockBehavior.Strict);

    public static TheoryData<string> NeverDeletableKinds => new(NeverDeletable.Keys);

    private static Dictionary<string, Func<BaseItem>> NeverDeletable { get; } = new()
    {
        ["UserView"] = () => new UserView(),
        ["CollectionFolder"] = () => new CollectionFolder(),
        ["AggregateFolder"] = () => new AggregateFolder(),
        ["BasePluginFolder"] = () => new PluginFolder(),
        ["Channel"] = () => new Channel(),
        ["Genre"] = () => new Genre(),
        ["MusicGenre"] = () => new MusicGenre(),
        ["Studio"] = () => new Studio(),
        ["Person"] = () => new Person(),
        ["Year"] = () => new Year(),
        ["LiveTvChannel"] = () => new LiveTvChannel(),
        ["LiveTvProgram"] = () => new LiveTvProgram(),
    };

    private ItemDeletionPolicy Policy => new(new Lazy<IChannelManager>(() => _channels.Object), _recordings, new Lazy<ICollectionFolderResolver>(() => _collections.Object));

    [Theory]
    [MemberData(nameof(NeverDeletableKinds))]
    public void StructureByNameAndLiveTvEntries_AreNeverDeletable_EvenOnALocalPath(string kind)
    {
        var item = NeverDeletable[kind]();
        item.Path = "/media/" + kind;

        Assert.False(Policy.CanDelete(item));
        Assert.False(Policy.CanDelete(item, Admin()));
    }

    [Fact]
    public void LocalFileOrFolder_IsDeletable_RemoteOneIsNot()
    {
        Assert.True(Policy.CanDelete(new Movie { Path = "/media/film.mkv" }));
        Assert.True(Policy.CanDelete(new Folder { Path = "/media/folder" }));
        Assert.False(Policy.CanDelete(new Movie { Path = "https://example.invalid/film.mkv" }));
    }

    [Fact]
    public void RootFolder_IsNotDeletable()
        => Assert.False(Policy.CanDelete(new Folder { Path = "/media", IsRoot = true }));

    [Fact]
    public void MusicArtist_IsDeletableOnlyAsAFolder_NotAsAByNameEntry()
    {
        Assert.False(Policy.CanDelete(new MusicArtist { Path = "/metadata/artists/a" }));
        Assert.True(Policy.CanDelete(new MusicArtist { ParentId = Guid.NewGuid() }));
    }

    [Fact]
    public void VideoBeingRecorded_IsNotDeletable_UntilTheRecordingEnds()
    {
        var video = new Movie { Id = Guid.NewGuid(), Path = "/recordings/show.ts" };
        Assert.True(Policy.CanDelete(video));

        var recording = new ActiveRecordingInfo
        {
            Path = video.Path,
            Timer = new TimerInfo { Status = RecordingStatus.InProgress },
            CancellationTokenSource = new CancellationTokenSource(),
        };
        _recordings[video.Id.ToString("N")] = recording;
        Assert.False(Policy.CanDelete(video));

        recording.Timer.Status = RecordingStatus.Completed;
        Assert.True(Policy.CanDelete(video));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ChannelItem_IsDeletableWhenItsChannelSaysSo(bool channelAllows)
    {
        var item = new Movie { ChannelId = Guid.NewGuid(), Path = "https://channel.invalid/a" };
        _channels.Setup(c => c.CanDelete(item)).Returns(channelAllows);

        Assert.Equal(channelAllows, Policy.CanDelete(item));
    }

    [Fact]
    public void Playlist_ItsOwnerOrAnAdministratorMayDelete_WhateverItsSource()
    {
        var owner = User();
        var playlist = new Playlist { OwnerUserId = owner.Id, Path = "https://example.invalid/list" };

        Assert.True(Policy.CanDelete(playlist, owner));
        Assert.True(Policy.CanDelete(playlist, Admin()));
        Assert.False(Policy.CanDelete(playlist, User(PermissionKind.EnableContentDeletion), []));
    }

    [Fact]
    public void BoxSet_RequiresCollectionManagement_NotContentDeletion()
    {
        var boxSet = new BoxSet { Path = "/metadata/collections/a" };

        Assert.True(Policy.CanDelete(boxSet, User(PermissionKind.EnableCollectionManagement)));
        Assert.True(Policy.CanDelete(boxSet, Admin()));
        Assert.False(Policy.CanDelete(boxSet, User(PermissionKind.EnableContentDeletion)));
    }

    [Fact]
    public void ContentDeletionPermission_StillRequiresADeletableItem()
    {
        var user = User(PermissionKind.EnableContentDeletion);

        Assert.True(Policy.CanDelete(new Movie { Path = "/media/film.mkv" }, user));
        Assert.False(Policy.CanDelete(new Folder { Path = "/media", IsRoot = true }, user));
    }

    [Fact]
    public void ChannelItem_FolderScopedRight_IsGrantedPerChannel()
    {
        var item = new Movie { ChannelId = Guid.NewGuid() };
        _channels.Setup(c => c.CanDelete(item)).Returns(true);
        var allowed = User();
        allowed.SetPreference(PreferenceKind.EnableContentDeletionFromFolders, [item.ChannelId]);

        Assert.True(Policy.CanDelete(item, allowed));
        Assert.False(Policy.CanDelete(item, User()));
    }

    [Fact]
    public void Entities_NoLongerDecideDeletion()
    {
        var names = new[] { "CanDelete", "IsAuthorizedToDelete" };

        foreach (var type in typeof(BaseItem).Assembly.GetTypes().Where(t => typeof(BaseItem).IsAssignableFrom(t)))
        {
            Assert.DoesNotContain(type.GetMethods(), m => names.Contains(m.Name));
        }
    }

    private static User User(params PermissionKind[] permissions)
    {
        var user = new User("u", "auth", "reset") { Id = Guid.NewGuid() };
        foreach (var permission in permissions)
        {
            user.SetPermission(permission, true);
        }

        return user;
    }

    private static User Admin() => User(PermissionKind.IsAdministrator);

    private sealed class PluginFolder : BasePluginFolder
    {
    }
}
