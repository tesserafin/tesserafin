using System;
using System.Collections.Generic;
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
/// Some items are looked up often, one by one, in tables that can be large. Each has an index for that.
/// </summary>
public sealed class ItemIndexTests : IDisposable
{
    private readonly MigratedSqliteDatabase _database = new();
    private readonly QueryPlans _plans = new();
    private readonly BaseItemRepository _repository;

    public ItemIndexTests()
    {
        _repository = new BaseItemRepository(
            _database.Factory(_plans),
            Mock.Of<IServerApplicationHost>(),
            new ItemTypeLookup(),
            Mock.Of<IServerConfigurationManager>(manager => manager.Configuration == new ServerConfiguration()),
            NullLogger<BaseItemRepository>.Instance,
            Mock.Of<IItemReadServices>());
    }

    public void Dispose() => _database.Dispose();

    [Fact]
    public void Guide_IsReadByChannel()
    {
        var now = new DateTime(2026, 12, 25, 20, 0, 0, DateTimeKind.Utc);
        var (news, films) = (Guid.NewGuid(), Guid.NewGuid());
        var onNow = Add(Program(news, now.AddMinutes(-10)));
        Add(Program(news, now.AddMinutes(-90)));
        Add(Program(news, now.AddMinutes(50)));
        Add(Program(films, now.AddMinutes(-10)));

        var programs = _repository.GetItemIdsList(new InternalItemsQuery
        {
            IncludeItemTypes = [BaseItemKind.LiveTvProgram],
            ChannelIds = [news],
            MaxStartDate = now,
            MinEndDate = now
        });

        Assert.Equal([onNow], programs);
        Assert.Contains(_plans.Reads, read => read.Contains("(Type=? AND ChannelId=? AND StartDate<?)", StringComparison.Ordinal));
    }

    [Fact]
    public void Titles_AreFoundByTheirExternalIds()
    {
        var byTmdb = Add(Film(("Tmdb", "603"), ("Imdb", "tt0133093")));
        var byImdb = Add(Film(("Imdb", "tt0234215")));
        Add(Film(("Tmdb", "604")));
        Add(Film(("Tvdb", "603")));

        var titles = _repository.GetItemIdsList(new InternalItemsQuery
        {
            HasAnyProviderIds = new Dictionary<string, string[]> { ["Tmdb"] = ["603", "605"], ["Imdb"] = ["tt0234215"] }
        });

        Assert.Equal(new[] { byTmdb, byImdb }.Order(), titles.Order());
        Assert.Contains(_plans.Reads, read => read.Contains("(ProviderId=? AND ProviderValue=?)", StringComparison.Ordinal));
    }

    [Fact]
    public void PageOfALibrary_IsReadInTheOrderOfTheTitles()
    {
        var library = Guid.NewGuid();
        foreach (var title in new[] { "c", "a", "d", "b" })
        {
            var film = Film();
            film.TopParentId = library;
            film.Name = film.SortName = title;
            Add(film);
            var version = Film();
            version.TopParentId = library;
            version.Name = version.SortName = title;
            version.PrimaryVersionId = film.Id;
            version.PresentationUniqueKey = film.PresentationUniqueKey;
            Add(version);
        }

        var page = _repository.GetItems(new InternalItemsQuery(new User("user", "auth", "reset"))
        {
            IncludeItemTypes = [BaseItemKind.Movie],
            TopParentIds = [library],
            OrderBy = [(ItemSortBy.SortName, SortOrder.Ascending)],
            StartIndex = 1,
            Limit = 2
        });

        Assert.Equal(["b", "c"], page.Items.Select(film => film.Name));
        Assert.Equal(4, page.TotalRecordCount);
        var read = Assert.Single(_plans.Reads, read => read.Contains("LIMIT", StringComparison.Ordinal) && read.Contains(" b USING ", StringComparison.Ordinal));
        Assert.StartsWith("SEARCH b USING INDEX IX_BaseItems_Type_TopParentId_SortName (Type=? AND TopParentId=?)", read, StringComparison.Ordinal);
    }

    private static BaseItemEntity Program(Guid channel, DateTime start)
        => new() { Id = Guid.NewGuid(), Type = "Tesserafin.Controller.LiveTv.LiveTvProgram", ChannelId = channel, StartDate = start, EndDate = start.AddHours(1) };

    private static BaseItemEntity Film(params (string Provider, string Value)[] ids)
    {
        var film = new BaseItemEntity { Id = Guid.NewGuid(), Type = "Tesserafin.Controller.Entities.Movies.Movie" };
        film.PresentationUniqueKey = film.Id.ToString("N");
        film.Provider = [.. ids.Select(id => new BaseItemProvider { ItemId = film.Id, Item = film, ProviderId = id.Provider, ProviderValue = id.Value })];
        return film;
    }

    private Guid Add(BaseItemEntity item)
    {
        using var context = _database.CreateDbContext();
        context.BaseItems.Add(item);
        context.SaveChanges();
        return item.Id;
    }
}
