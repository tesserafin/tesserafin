using System;
using System.Linq;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Tesserafin.Controller;
using Tesserafin.Controller.Configuration;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Library;
using Tesserafin.Data.Entities;
using Tesserafin.Data.Enums;
using Tesserafin.Model.Configuration;
using Tesserafin.Server.Core.Data;
using Tesserafin.Server.Implementations.Item;
using Tesserafin.Server.Implementations.Tests.Data;
using Xunit;

namespace Tesserafin.Server.Implementations.Tests.Item;

/// <summary>
/// The latest titles of a library: its films, or one entry for each show with the episode, the season or the show
/// that was added.
/// </summary>
public sealed class LatestItemsTests : IDisposable
{
    private static readonly DateTime _today = new(2026, 12, 25, 12, 0, 0, DateTimeKind.Utc);
    private readonly MigratedSqliteDatabase _database = new();
    private readonly QueryPlans _plans = new();
    private readonly BaseItemRepository _repository;

    public LatestItemsTests()
    {
        _repository = new BaseItemRepository(
            _database.Factory(_plans),
            Mock.Of<IServerApplicationHost>(),
            new ItemTypeLookup(),
            Mock.Of<IServerConfigurationManager>(manager => manager.Configuration == new ServerConfiguration()),
            NullLogger<BaseItemRepository>.Instance,
            Mock.Of<IItemReadServices>());
    }

    public void Dispose()
    {
        Assert.NotEqual(0, _plans.Checked);
        Assert.Empty(_plans.RepeatedReads);
        _database.Dispose();
    }

    [Fact]
    public void ShowsWithTheSameName_AreBothListed()
    {
        AddShow("Battlestar Galactica", [2, 0]);
        AddShow("Battlestar Galactica", [30, 20, 9]);

        Assert.Equal(["Battlestar Galactica S1E2", "Battlestar Galactica S1E3"], Latest());
    }

    [Fact]
    public void Entry_IsWhatWasAdded()
    {
        AddShow("One episode", [40, 39], [5, 0]);
        AddShow("A season", [40, 39], [1, 1]);
        AddShow("A show of one season", [2, 2]);
        AddShow("Two seasons", [3, 3], [3, 3]);
        AddShow("Too late", [90, 90], [90, 90]);

        Assert.Equal(["One episode S2E2", "A season S2", "A show of one season", "Two seasons"], Latest(4));
    }

    [Fact]
    public void Films_AreListedFromTheLastOneAdded_WithoutTheirOtherVersions()
    {
        using (var context = _database.CreateDbContext())
        {
            foreach (var (name, age) in new[] { ("Old", 30), ("Last", 0), ("Recent", 2) })
            {
                var film = Item("Movies.Movie", name);
                film.DateCreated = _today.AddDays(-age);
                var version = Item("Movies.Movie", name + " - 4K");
                version.DateCreated = _today;
                version.PrimaryVersionId = film.Id;
                version.PresentationUniqueKey = film.PresentationUniqueKey;
                film.MediaType = version.MediaType = "Video";
                context.BaseItems.AddRange(film, version);
            }

            context.SaveChanges();
        }

        var films = _repository.GetLatestItemList(new InternalItemsQuery(new User("user", "auth", "reset")) { IsFolder = false, MediaTypes = [MediaType.Video], Limit = 2 }, CollectionType.movies);

        Assert.Equal(["Last", "Recent"], films.Select(film => film.Name));
    }

    private string[] Latest(int? limit = null)
        => [.. _repository.GetLatestItemList(new InternalItemsQuery { IncludeItemTypes = [BaseItemKind.Episode], Limit = limit }, CollectionType.tvshows).Select(item => item.Name)];

    // Each season has the age of its episodes, in days.
    private void AddShow(string name, params int[][] seasons)
    {
        using var context = _database.CreateDbContext();
        var show = Item("TV.Series", name);
        context.BaseItems.Add(show);
        foreach (var (number, episodes) in seasons.Index())
        {
            var season = Item("TV.Season", $"{name} S{number + 1}");
            season.SeriesId = show.Id;
            context.BaseItems.Add(season);
            foreach (var (index, age) in episodes.Index())
            {
                var episode = Item("TV.Episode", $"{name} S{number + 1}E{index + 1}");
                episode.SeriesId = show.Id;
                episode.SeriesName = name;
                episode.SeriesPresentationUniqueKey = show.PresentationUniqueKey;
                episode.SeasonId = season.Id;
                episode.DateCreated = _today.AddDays(-age);
                context.BaseItems.Add(episode);
            }
        }

        context.SaveChanges();
    }

    private static BaseItemEntity Item(string type, string name)
    {
        var id = Guid.NewGuid();
        return new BaseItemEntity { Id = id, Type = "Tesserafin.Controller.Entities." + type, Name = name, PresentationUniqueKey = id.ToString("N") };
    }
}
