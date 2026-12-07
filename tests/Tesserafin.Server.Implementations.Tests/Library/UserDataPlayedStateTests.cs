using System;
using System.Linq;
using Microsoft.EntityFrameworkCore;
using Moq;
using Tesserafin.Controller.Configuration;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Entities.Movies;
using Tesserafin.Controller.Library;
using Tesserafin.Controller.Persistence;
using Tesserafin.Data.Entities;
using Tesserafin.Database.Implementations;
using Tesserafin.Model.Configuration;
using Tesserafin.Server.Core.Library;
using Tesserafin.Server.Core.Sorting;
using Xunit;

namespace Tesserafin.Server.Implementations.Tests.Library;

public sealed class UserDataPlayedStateTests
{
    private readonly User _user = new("u", "auth", "reset") { Id = Guid.NewGuid() };
    private readonly Mock<IItemRepository> _repository = new(MockBehavior.Strict);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Folder_IsPlayedWhenTheRepositorySaysEveryDescendantIs_IgnoringItsOwnUserData(bool played)
    {
        var folder = new Folder { Id = Guid.NewGuid() };
        _repository.Setup(r => r.GetIsPlayed(_user, folder.Id, true)).Returns(played);

        Assert.Equal(played, CreateManager().IsPlayed(_user, folder, Data(played: !played)));
        _repository.Verify(r => r.GetIsPlayed(_user, folder.Id, true), Times.Once);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Leaf_IsPlayedFromItsUserData_WithoutTheRepository(bool played)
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

    private static UserItemData Data(bool played) => new() { Key = "key", Played = played };

    private UserDataManager CreateManager()
    {
        var configuration = new Mock<IServerConfigurationManager>();
        configuration.SetupGet(c => c.Configuration).Returns(new ServerConfiguration());
        return new UserDataManager(
            configuration.Object,
            Mock.Of<IDbContextFactory<TesserafinDbContext>>(),
            Mock.Of<IItemCountService>(),
            new Lazy<IItemRepository>(() => _repository.Object));
    }
}
