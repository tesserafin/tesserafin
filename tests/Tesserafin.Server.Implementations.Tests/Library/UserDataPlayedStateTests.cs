using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.EntityFrameworkCore;
using Moq;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Entities.Audio;
using Tesserafin.Controller.Entities.Movies;
using Tesserafin.Controller.Entities.TV;
using Tesserafin.Controller.Library;
using Tesserafin.Controller.Persistence;
using Tesserafin.Data.Entities;
using Tesserafin.Database.Implementations;
using Tesserafin.Server.Core.Library;
using Tesserafin.Server.Core.Sorting;
using Xunit;

namespace Tesserafin.Server.Implementations.Tests.Library;

public sealed class UserDataPlayedStateTests
{
    private readonly User _user = new("u") { Id = Guid.NewGuid() };
    private readonly Mock<IItemCountService> _counts = new(MockBehavior.Strict);

    [Theory]
    [InlineData(0, 0, 0, true, false)]
    [InlineData(2, 2, 0, true, false)]
    [InlineData(2, 2, 1, true, true)]
    [InlineData(1, 2, 0, false, true)]
    [InlineData(0, 2, 1, false, true)]
    [InlineData(0, 2, 0, false, false)]
    public void Folder_IsPlayedOrStartedFromItsMedia_IgnoringItsOwnUserData(int played, int total, int inProgress, bool expected, bool started)
    {
        var folder = new Folder { Id = Guid.NewGuid() };
        var counts = new Dictionary<Guid, MediaCounts>();
        if (total > 0)
        {
            counts[folder.Id] = new MediaCounts(played, total, inProgress);
        }

        _counts.Setup(c => c.GetPlayedAndTotalCounts(new[] { folder.Id }, _user)).Returns(counts);

        Assert.Equal(expected, CreateManager().IsPlayed(_user, folder, Data(played: !expected)));
        var dto = CreateManager().GetUserDataDto(folder, _user)!;
        Assert.Equal((expected, total - played, started), (dto.Played, dto.UnplayedItemCount, dto.IsStarted));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Leaf_IsPlayedFromItsUserData_WithoutACount(bool played)
        => Assert.Equal(played, CreateManager().IsPlayed(_user, new Movie { Id = Guid.NewGuid() }, Data(played: played)));

    [Fact]
    public void Leaf_WithNoStoredUserData_IsNotPlayedNorFavorite()
    {
        var movie = new Movie { Id = Guid.NewGuid() };
        var manager = CreateManager();

        Assert.False(manager.IsPlayed(_user, movie));
        Assert.False(manager.IsFavoriteOrLiked(_user, movie));
    }

    [Theory]
    [InlineData(false, null, false)]
    [InlineData(false, false, false)]
    [InlineData(true, null, true)]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    public void FavoriteOrLiked_IsEitherFlag(bool favorite, bool? likes, bool expected)
    {
        var data = Data(played: false);
        data.IsFavorite = favorite;
        data.Likes = likes;

        Assert.Equal(expected, CreateManager().IsFavoriteOrLiked(_user, new Movie { Id = Guid.NewGuid() }, data));
    }

    [Fact]
    public void NoUser_IsRefused()
    {
        var manager = CreateManager();

        Assert.Throws<ArgumentNullException>(() => manager.IsPlayed(null!, new Movie(), Data(played: true)));
        Assert.Throws<ArgumentNullException>(() => manager.IsFavoriteOrLiked(null!, new Movie(), Data(played: true)));
    }

    [Fact]
    public void Comparers_OrderByTheManagersPredicates()
    {
        var played = new Movie { Id = Guid.NewGuid() };
        var unplayed = new Movie { Id = Guid.NewGuid() };
        var userData = new Mock<IUserDataManager>(MockBehavior.Strict);
        userData.Setup(u => u.IsPlayed(_user, played, null)).Returns(true);
        userData.Setup(u => u.IsPlayed(_user, unplayed, null)).Returns(false);
        userData.Setup(u => u.IsFavoriteOrLiked(_user, played, null)).Returns(true);
        userData.Setup(u => u.IsFavoriteOrLiked(_user, unplayed, null)).Returns(false);
        BaseItem[] items = [unplayed, played];

        Assert.Equal([played, unplayed], items.Order(new IsPlayedComparer { User = _user, UserDataManager = userData.Object }));
        Assert.Equal([unplayed, played], new BaseItem[] { played, unplayed }.Order(new IsUnplayedComparer { User = _user, UserDataManager = userData.Object }));
        Assert.Equal([played, unplayed], items.Order(new IsFavoriteOrLikeComparer { User = _user, UserDataManager = userData.Object }));
    }

    [Fact]
    public void Entities_NoLongerAnswerUserDataPredicates()
    {
        foreach (var name in new[] { "IsPlayed", "IsUnplayed", "IsFavoriteOrLiked" })
        {
            Assert.Null(typeof(BaseItem).GetMethod(name));
            Assert.Null(typeof(Folder).GetMethod(name));
        }

        Assert.Null(typeof(IItemReadServices).GetMethod("IsPlayed"));
    }

    /// <summary>The thresholds of docs/playback-progress.md, for an episode of 1,000 seconds.</summary>
    /// <param name="seconds">Where the viewer stops.</param>
    /// <param name="played">Whether the episode is then played.</param>
    /// <param name="position">The resume position, in seconds.</param>
    [Theory]
    [InlineData(49, false, 0)]
    [InlineData(50, false, 50)]
    [InlineData(900, false, 900)]
    [InlineData(901, true, 0)]
    public void Progress_IsKeptBetweenFiveAndNinetyPercent(int seconds, bool played, int position)
    {
        var data = Data(played: false);

        CreateManager().UpdatePlayState(Episode(1000), data, TimeSpan.FromSeconds(seconds).Ticks);

        Assert.Equal(played, data.Played);
        Assert.Equal(TimeSpan.FromSeconds(position).Ticks, data.PlaybackPositionTicks);
        Assert.Equal(played || position > 0, data.LastPlayedDate.HasValue);
    }

    /// <summary>A book has no minutes: its place is a part of one second.</summary>
    /// <param name="part">The part of the book before the page.</param>
    /// <param name="played">Whether the book is then read.</param>
    /// <param name="position">The place it keeps.</param>
    [Theory]
    [InlineData(0, false, 0)]
    [InlineData(0.01, false, 0.01)]
    [InlineData(0.97, false, 0.97)]
    [InlineData(1, true, 0)]
    public void Book_KeepsEveryPlace_AndIsReadAtItsLastPage(double part, bool played, double position)
    {
        var data = Data(played: false);

        var finished = CreateManager().UpdatePlayState(new Book(), data, (long)(part * TimeSpan.TicksPerSecond));

        Assert.Equal((played, played), (finished, data.Played));
        Assert.Equal((long)(position * TimeSpan.TicksPerSecond), data.PlaybackPositionTicks);
    }

    [Theory]
    [InlineData(60, false, 60)]
    [InlineData(290, true, 0)]
    public void ShortItem_FollowsTheSameLimits(int seconds, bool played, int position)
    {
        var data = Data(played: false);

        CreateManager().UpdatePlayState(Episode(299), data, TimeSpan.FromSeconds(seconds).Ticks);

        Assert.Equal(played, data.Played);
        Assert.Equal(TimeSpan.FromSeconds(position).Ticks, data.PlaybackPositionTicks);
    }

    [Fact]
    public void GlanceAtAPlayedEpisode_KeepsItsDate()
    {
        var before = new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc);
        var episode = Episode(1000);
        var data = Data(played: true);
        data.LastPlayedDate = before;

        PlayedStateTransitions.MarkStarted(episode, data, DateTime.UtcNow);
        CreateManager().UpdatePlayState(episode, data, TimeSpan.FromSeconds(8).Ticks);

        Assert.Equal(before, data.LastPlayedDate);
        Assert.True(data.Played);
    }

    [Theory]
    [InlineData(500)]
    [InlineData(990)]
    public void RewatchPastTheThreshold_MovesTheDate_AndStaysPlayed(int seconds)
    {
        var before = new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc);
        var episode = Episode(1000);
        var data = Data(played: true);
        data.LastPlayedDate = before;

        PlayedStateTransitions.MarkStarted(episode, data, DateTime.UtcNow);
        CreateManager().UpdatePlayState(episode, data, TimeSpan.FromSeconds(seconds).Ticks);

        Assert.True(data.LastPlayedDate > before);
        Assert.True(data.Played);
    }

    [Fact]
    public void StartOfAnItemNeverPlayedOrWithoutResume_SetsTheDate()
    {
        var now = DateTime.UtcNow;
        var fresh = Data(played: false);
        var track = Data(played: true);

        PlayedStateTransitions.MarkStarted(Episode(1000), fresh, now);
        PlayedStateTransitions.MarkStarted(new Audio { Id = Guid.NewGuid() }, track, now);

        Assert.Equal(now, fresh.LastPlayedDate);
        Assert.False(fresh.Played);
        Assert.Equal(now, track.LastPlayedDate);
    }

    private static Episode Episode(int seconds)
        => new() { Id = Guid.NewGuid(), RunTimeTicks = TimeSpan.FromSeconds(seconds).Ticks };

    private static UserItemData Data(bool played) => new() { Key = "key", Played = played };

    private UserDataManager CreateManager()
        => new(Mock.Of<IDbContextFactory<TesserafinDbContext>>(), _counts.Object);
}
