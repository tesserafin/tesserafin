using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.EntityFrameworkCore;
using Tesserafin.Controller.Entities;
using Tesserafin.Data.Entities;
using Tesserafin.Data.Enums;
using Tesserafin.Server.Core.Data;
using Tesserafin.Server.Implementations.Item;
using Tesserafin.Server.Implementations.Tests.Data;
using Xunit;

namespace Tesserafin.Server.Implementations.Tests.Item;

/// <summary>
/// The credits of the items, and the people they name.
/// </summary>
public sealed class PeopleRepositoryTests : IDisposable
{
    private readonly MigratedSqliteDatabase _database = new();
    private readonly QueryPlans _plans = new();
    private readonly PeopleRepository _people;
    private readonly Guid _film = Guid.NewGuid();
    private readonly Guid _other = Guid.NewGuid();

    public PeopleRepositoryTests()
    {
        _people = new PeopleRepository(_database.Factory(_plans), new ItemTypeLookup());
        using var context = _database.CreateDbContext();
        context.BaseItems.AddRange(
            new BaseItemEntity { Id = _film, Type = "Film", Name = "film" },
            new BaseItemEntity { Id = _other, Type = "Film", Name = "other" });
        context.SaveChanges();
    }

    public void Dispose() => _database.Dispose();

    [Theory]
    [InlineData("Tom Hanks", "tom hanks")]
    [InlineData("Éric Rohmer", "Éric Rohmer")]
    [InlineData("Éric Rohmer", "ÉRIC ROHMER")]
    [InlineData("宮崎駿", "宮崎駿")]
    public void APerson_IsStoredOnce(string name, string nameInAnotherFilm)
    {
        _people.UpdatePeople(_film, [Actor(name)]);
        _people.UpdatePeople(_film, [Actor(name)]);
        _people.UpdatePeople(_other, [Actor(nameInAnotherFilm)]);

        using var context = _database.CreateDbContext();
        Assert.Equal(name, Assert.Single(context.Peoples).Name);
        Assert.Equal(2, context.PeopleBaseItemMap.Count());
    }

    [Theory]
    [InlineData("rohmer", "Éric Rohmer")]
    [InlineData("éric", "Éric Rohmer")]
    [InlineData("eric", "Éric Rohmer")]
    [InlineData("ANDRÉ", "André Dussollier")]
    [InlineData("andré", "André Dussollier")]
    [InlineData("andre", "André Dussollier")]
    [InlineData("50 c", "50 Cent")]
    public void Search_IgnoresCaseAndAccents(string term, string found)
    {
        Seed();

        Assert.Equal([found], Names(new InternalPeopleQuery { NameContains = term }));
    }

    [Fact]
    public void List_IsInAlphabeticalOrder()
    {
        Seed();

        Assert.Equal(["50 Cent", "André Dussollier", "Emma Stone", "Éric Rohmer", "Eva Green", "Tom Hanks"], Names(new InternalPeopleQuery()));
    }

    [Fact]
    public void Letters_SelectTheNamesThatStartWithThem()
    {
        Seed();

        Assert.Equal(["Emma Stone", "Éric Rohmer", "Eva Green"], Names(new InternalPeopleQuery { NameStartsWith = "E" }));
        Assert.Equal(["50 Cent"], Names(new InternalPeopleQuery { NameLessThan = "A" }));
        Assert.Equal(["Eva Green", "Tom Hanks"], Names(new InternalPeopleQuery { NameStartsWithOrGreater = "Ev" }));
    }

    [Fact]
    public void Credits_KeepTheirOrderAndRoles()
    {
        _people.UpdatePeople(_film, [Actor("Emma Stone", "Mia"), Actor("Ryan Gosling", "Sebastian"), new PersonInfo { Name = "Damien Chazelle", Type = PersonKind.Director }]);
        Assert.Equal(["Emma Stone Mia", "Ryan Gosling Sebastian", "Damien Chazelle "], Credits());

        _people.UpdatePeople(_film, [Actor("Ryan Gosling", "Seb"), Actor("Emma Stone", "Mia"), Actor("Emma Stone", "Mia again"), Actor("J. K. Simmons", "Bill")]);
        Assert.Equal(["Ryan Gosling Seb", "Emma Stone Mia", "J. K. Simmons Bill"], Credits());

        Assert.NotEqual(0, _plans.Checked);
        Assert.Empty(_plans.Scans);
    }

    [Fact]
    public void Credits_AreNamedTheSameWayInEveryFilm()
    {
        _people.UpdatePeople(_film, [Actor("Penélope Cruz")]);
        var credit = Actor("Penelope Cruz");

        _people.UpdatePeople(_other, [credit]);

        Assert.Equal("Penélope Cruz", credit.Name);
    }

    [Fact]
    public void Page_HasTheTotalOfTheWholeList()
    {
        Seed();

        var page = _people.GetPeople(new InternalPeopleQuery { StartIndex = 2, Limit = 2 });

        Assert.Equal(["Emma Stone", "Éric Rohmer"], page.Items.Select(person => person.Name));
        Assert.Equal((2, 6), (page.StartIndex, page.TotalRecordCount));
    }

    [Fact]
    public void Upgrade_MergesThePeopleStoredSeveralTimes()
    {
        using var database = new MigratedSqliteDatabase("20261225154134_VersionLinkIndex");
        using (var context = database.CreateDbContext())
        {
            context.Database.ExecuteSql(
                $"""
                INSERT INTO BaseItems (Id, Type, Name, CleanName, IsFolder, IsInMixedFolder, IsLocked, IsMovie, IsRepeat, IsSeries, IsVirtualItem) VALUES
                    ({_film}, 'Film', 'film', 'film', 0, 0, 0, 0, 0, 0, 0),
                    ({_other}, 'Film', 'other', 'other', 0, 0, 0, 0, 0, 0, 0),
                    ({Guid.NewGuid()}, 'Tesserafin.Controller.Entities.Person', 'Éric Rohmer', 'eric rohmer', 0, 0, 0, 0, 0, 0, 0);
                INSERT INTO Peoples (Id, Name, PersonType) VALUES
                    ('1', 'Éric Rohmer', 'Actor'), ('2', 'Éric Rohmer', 'Actor'), ('3', 'Éric Rohmer', 'Director'), ('4', 'Emma Stone', NULL);
                INSERT INTO PeopleBaseItemMap (ItemId, PeopleId, Role, ListOrder) VALUES
                    ({_film}, '1', 'Himself', 0), ({_film}, '2', 'Himself again', 1), ({_film}, '3', '', 2), ({_other}, '2', 'A passer-by', 0), ({_other}, '4', '', 1);
                """);
            context.Database.Migrate();
        }

        using var upgraded = database.CreateDbContext();
        Assert.Equal(
            ["1 eric rohmer Actor", "3 eric rohmer Director", "4 emma stone Unknown"],
            upgraded.Database.SqlQuery<string>($"SELECT Id || ' ' || CleanName || ' ' || PersonType AS Value FROM Peoples ORDER BY Id"));
        Assert.Equal(
            ["film 1 Himself", "film 3 ", "other 1 A passer-by", "other 4 "],
            upgraded.Database.SqlQuery<string>($"SELECT i.Name || ' ' || c.PeopleId || ' ' || c.Role AS Value FROM PeopleBaseItemMap c JOIN BaseItems i ON i.Id = c.ItemId ORDER BY i.Name, c.PeopleId"));
    }

    private void Seed()
        => _people.UpdatePeople(_film, [Actor("Tom Hanks"), Actor("Éric Rohmer"), Actor("Emma Stone"), Actor("André Dussollier"), Actor("Eva Green"), Actor("50 Cent")]);

    private string[] Names(InternalPeopleQuery query) => _people.GetPeople(query).Items.Select(person => person.Name).ToArray();

    private string[] Credits() => [.. _people.GetPeopleByItems([_film]).GetValueOrDefault(_film, []).Select(person => $"{person.Name} {person.Role}")];

    private static PersonInfo Actor(string name, string? role = null) => new() { Name = name, Role = role, Type = PersonKind.Actor };
}
