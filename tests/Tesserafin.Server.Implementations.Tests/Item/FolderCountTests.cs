using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Tesserafin.Controller;
using Tesserafin.Controller.Configuration;
using Tesserafin.Controller.Library;
using Tesserafin.Controller.Persistence;
using Tesserafin.Data.Entities;
using Tesserafin.Database.Implementations;
using Tesserafin.Model.Configuration;
using Tesserafin.Server.Core.Data;
using Tesserafin.Server.Implementations.Item;
using Tesserafin.Server.Integration.Tests.Data;
using Xunit;

namespace Tesserafin.Server.Implementations.Tests.Item;

/// <summary>
/// How many media a folder holds, how many of them a user has played, and how many children it shows.
/// </summary>
public sealed class FolderCountTests : IDisposable
{
    private readonly MigratedSqliteDatabase _database = new();
    private readonly QueryPlans _plans = new();
    private readonly TesserafinDbContext _context;
    private readonly ItemCountService _counts;
    private readonly User _user = new("viewer") { MaxParentalRatingScore = 12 };
    private readonly User _other = new("other");

    public FolderCountTests()
    {
        _context = _database.CreateDbContext();
        _context.Users.AddRange(_user, _other);
        _context.SaveChanges();
        var configuration = Mock.Of<IServerConfigurationManager>(manager => manager.Configuration == new ServerConfiguration());
        var contexts = _database.Factory(_plans);
        var repository = new BaseItemRepository(contexts, Mock.Of<IServerApplicationHost>(), new ItemTypeLookup(), NullLogger<BaseItemRepository>.Instance, Mock.Of<IItemReadServices>());
        _counts = new ItemCountService(contexts, new ItemTypeLookup(), repository);
    }

    public void Dispose()
    {
        _context.Dispose();
        _database.Dispose();
    }

    [Fact]
    public void SeriesAndSeason_CountTheEpisodesOfTheUser()
    {
        var series = Folder("TV.Series");
        var first = Folder("TV.Season", series);
        var second = Folder("TV.Season", series);
        var empty = Folder("TV.Season", series);
        Played(_user, Media("TV.Episode", first, series));
        Played(_other, Media("TV.Episode", first, series));
        LeftInTheMiddle(_user, Media("TV.Episode", second, series));
        LeftInTheMiddle(_other, Media("TV.Episode", second, series));
        Media("TV.Episode", second, series).IsVirtualItem = true;
        Media("TV.Episode", second, series).InheritedParentalRatingValue = 18;

        var counts = Counts(series, first, second, empty);

        Assert.Equal(new MediaCounts(1, 4, 1), counts(series));
        Assert.Equal(new MediaCounts(1, 2, 0), counts(first));
        Assert.Equal(new MediaCounts(0, 2, 1), counts(second));
        Assert.Equal(new MediaCounts(0, 0, 0), counts(empty));
    }

    [Fact]
    public void Collection_CountsEachMediaOnce_AtAnyDepth()
    {
        var library = Folder("Folder");
        var series = Folder("TV.Series", library);
        Media("TV.Episode", series, library);
        Played(_user, Media("TV.Episode", series, library));
        var film = Media("Movies.Movie", library);
        var sequel = Media("Movies.Movie", library);
        Played(_user, film);
        var inner = Folder("Movies.BoxSet");
        Link(inner, film, sequel);
        var outer = Folder("Movies.BoxSet");
        Link(outer, series, film, inner);
        Link(inner, outer);

        var counts = Counts(outer, inner);

        Assert.Equal(new MediaCounts(2, 4, 0), counts(outer));
        Assert.Equal(new MediaCounts(2, 4, 0), counts(inner));
    }

    [Fact]
    public void Children_AreThoseThatTheUserSeesInTheFolder()
    {
        var library = Folder("Folder");
        var series = Folder("TV.Series", library);
        Folder("TV.Season", series, library);
        Folder("TV.Season", series, library).IsVirtualItem = true;
        var film = Media("Movies.Movie", library);
        Media("Movies.Movie", library).InheritedParentalRatingValue = 18;
        var playlist = Folder("Playlists.Playlist");
        Link(playlist, film, series);
        _context.SaveChanges();

        var children = _counts.GetChildCounts([library.Id, series.Id, playlist.Id, film.Id], _user);

        Assert.Equal(2, children[library.Id]);
        Assert.Equal(1, children[series.Id]);
        Assert.Equal(2, children[playlist.Id]);
        Assert.False(children.ContainsKey(film.Id));
        Assert.Empty(_plans.RepeatedReads);
    }

    [Fact]
    public void Seasons_AreCountedWithoutTheSpecials()
    {
        var series = Folder("TV.Series");
        var unsorted = Folder("TV.Series");
        Season(series, 0);
        Season(series, 1);
        Season(series, 2);
        Season(series, 3).IsVirtualItem = true;
        Season(series, 4).InheritedParentalRatingValue = 18;
        Season(series, null);
        Media("TV.Episode", unsorted);
        _context.SaveChanges();

        var seasons = _counts.GetSeasonCounts([series.Id, unsorted.Id], _user);

        Assert.Equal(2, Assert.Single(seasons).Value);
        Assert.Empty(_plans.RepeatedReads);
    }

    private BaseItemEntity Season(BaseItemEntity series, int? number)
    {
        var season = Folder("TV.Season", series);
        season.IndexNumber = number;
        return season;
    }

    private Func<BaseItemEntity, MediaCounts> Counts(params BaseItemEntity[] folders)
    {
        _context.SaveChanges();
        var counts = _counts.GetPlayedAndTotalCounts([.. folders.Select(folder => folder.Id)], _user);
        Assert.NotEqual(0, _plans.Checked);
        Assert.Empty(_plans.RepeatedReads);
        return folder => counts.GetValueOrDefault(folder.Id);
    }

    private BaseItemEntity Folder(string type, params BaseItemEntity[] ancestors) => Add(type, true, ancestors);

    private BaseItemEntity Media(string type, params BaseItemEntity[] ancestors) => Add(type, false, ancestors);

    private BaseItemEntity Add(string type, bool isFolder, BaseItemEntity[] ancestors)
    {
        var item = new BaseItemEntity { Id = Guid.NewGuid(), Type = "Tesserafin.Controller.Entities." + type, IsFolder = isFolder, ParentId = ancestors.FirstOrDefault()?.Id };
        _context.BaseItems.Add(item);
        _context.AncestorIds.AddRange(ancestors.Select(ancestor => new AncestorId { ItemId = item.Id, ParentItemId = ancestor.Id, Item = null!, ParentItem = null! }));
        return item;
    }

    private void Link(BaseItemEntity folder, params BaseItemEntity[] children)
        => _context.LinkedChildren.AddRange(children.Select(child => new LinkedChildEntity { ParentId = folder.Id, ChildId = child.Id, ChildType = LinkedChildType.Manual }));

    private void Played(User user, BaseItemEntity item) => Keep(user, item, true, 0);

    private void LeftInTheMiddle(User user, BaseItemEntity item) => Keep(user, item, false, TimeSpan.TicksPerMinute);

    private void Keep(User user, BaseItemEntity item, bool played, long position)
        => _context.UserData.Add(new UserData { ItemId = item.Id, Item = null!, UserId = user.Id, User = null!, CustomDataKey = item.Id.ToString("N"), Played = played, PlaybackPositionTicks = position });
}
