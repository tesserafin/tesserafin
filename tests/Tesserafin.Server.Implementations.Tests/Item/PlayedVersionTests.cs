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
/// A film can have several versions, and each keeps its own progress.
/// </summary>
public sealed class PlayedVersionTests : IDisposable
{
    private static readonly DateTime _date = new(2026, 1, 1, 20, 0, 0, DateTimeKind.Utc);

    private readonly MigratedSqliteDatabase _database = new();
    private readonly QueryPlans _plans = new();
    private readonly BaseItemRepository _repository;
    private readonly User _user = new("viewer", "auth", "reset");
    private readonly User _other = new("other", "auth", "reset");
    private readonly BaseItemEntity _film = Film("A film");
    private readonly BaseItemEntity _version;
    private readonly BaseItemEntity _later = Film("Another film");

    public PlayedVersionTests()
    {
        _version = Film("A film, longer");
        _version.PrimaryVersionId = _film.Id;
        var configuration = Mock.Of<IServerConfigurationManager>(manager => manager.Configuration == new ServerConfiguration());
        _repository = new BaseItemRepository(
            _database.Factory(_plans),
            Mock.Of<IServerApplicationHost>(),
            new ItemTypeLookup(),
            configuration,
            NullLogger<BaseItemRepository>.Instance,
            Mock.Of<IItemReadServices>());
        using var context = _database.CreateDbContext();
        context.Users.AddRange(_user, _other);
        context.BaseItems.AddRange(_film, _version, _later);
        context.SaveChanges();
    }

    public void Dispose() => _database.Dispose();

    [Fact]
    public void Resume_FindsTheVersionThatWasPlayed()
    {
        Played(_version, _date, position: 100);

        Assert.Equal([_version.Id], Resume());
    }

    [Fact]
    public void Resume_KeepsTheVersionPlayedLast()
    {
        Played(_film, _date, position: 100);
        Played(_version, _date.AddDays(1), position: 50);
        Played(_later, _date.AddDays(2), position: 10);

        Assert.Equal([_later.Id, _version.Id], Resume());
    }

    [Fact]
    public void Resume_KeepsOneOfTwoVersionsPlayedAtTheSameTime()
    {
        Played(_film, _date, position: 100);
        Played(_version, _date, position: 50);

        Assert.Equal([_film.Id.CompareTo(_version.Id) < 0 ? _film.Id : _version.Id], Resume());
    }

    [Fact]
    public void Resume_KeepsAVersionWhoseOtherVersionIsFinished()
    {
        Played(_film, _date.AddDays(1), position: 0);
        Played(_version, _date, position: 50);

        Assert.Equal([_version.Id], Resume());
    }

    [Fact]
    public void DatePlayed_IsTheDateOfTheVersionPlayedLast()
    {
        Played(_film, _date, position: 0);
        Played(_later, _date.AddDays(1), position: 0);
        Assert.Equal([_later.Id, _film.Id], ByDatePlayed());

        Played(_version, _date.AddDays(2), position: 0);
        Assert.Equal([_film.Id, _later.Id], ByDatePlayed());
    }

    [Fact]
    public void DatePlayed_IsTheDateOfThatUser()
    {
        Played(_film, _date, position: 0);
        Played(_later, _date.AddDays(1), position: 0);
        Played(_film, _date.AddDays(2), position: 0, _other);

        Assert.Equal([_later.Id, _film.Id], ByDatePlayed());
    }

    private Guid[] Resume()
        => Find(new InternalItemsQuery(_user) { IsResumable = true, OrderBy = [(ItemSortBy.DatePlayed, SortOrder.Descending)] });

    private Guid[] ByDatePlayed()
        => Find(new InternalItemsQuery(_user) { IncludeItemTypes = [BaseItemKind.Movie], OrderBy = [(ItemSortBy.DatePlayed, SortOrder.Descending)] });

    private Guid[] Find(InternalItemsQuery query)
    {
        var found = _repository.GetItemIdsList(query);
        Assert.NotEqual(0, _plans.Checked);
        Assert.Empty(_plans.RepeatedReads);
        return found.ToArray();
    }

    private void Played(BaseItemEntity film, DateTime date, long position, User? user = null)
    {
        using var context = _database.CreateDbContext();
        context.UserData.Add(new UserData
        {
            ItemId = film.Id,
            Item = null!,
            UserId = (user ?? _user).Id,
            User = null!,
            CustomDataKey = film.Id.ToString("N"),
            LastPlayedDate = date,
            PlaybackPositionTicks = position,
            Played = position == 0,
        });
        context.SaveChanges();
    }

    private static BaseItemEntity Film(string name)
        => new() { Id = Guid.NewGuid(), Type = "Tesserafin.Controller.Entities.Movies.Movie", MediaType = "Video", Name = name, SortName = name, PresentationUniqueKey = name };
}
