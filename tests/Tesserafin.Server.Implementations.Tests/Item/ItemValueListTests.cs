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
using Tesserafin.Database.Implementations;
using Tesserafin.Model.Configuration;
using Tesserafin.Server.Core.Data;
using Tesserafin.Server.Implementations.Item;
using Tesserafin.Server.Implementations.Tests.Data;
using Xunit;

namespace Tesserafin.Server.Implementations.Tests.Item;

/// <summary>
/// The lists of genres, tags and studios have only what the items of the request have.
/// </summary>
public sealed class ItemValueListTests : IDisposable
{
    private readonly MigratedSqliteDatabase _database = new();
    private readonly QueryPlans _plans = new();
    private readonly BaseItemRepository _repository;

    public ItemValueListTests()
    {
        _repository = new BaseItemRepository(
            _database.Factory(_plans),
            Mock.Of<IServerApplicationHost>(),
            new ItemTypeLookup(),
            Mock.Of<IServerConfigurationManager>(manager => manager.Configuration == new ServerConfiguration()),
            NullLogger<BaseItemRepository>.Instance,
            Mock.Of<IItemReadServices>());
        using var context = _database.CreateDbContext();
        Add(context, "Movies.Movie", "A film", (ItemValueType.Genre, "Comedy"), (ItemValueType.Tags, "heist"), (ItemValueType.Studios, "Pathé"));
        Add(context, "Movies.Movie", "Another film", (ItemValueType.Genre, "COMEDY"));
        Add(context, "TV.Series", "A series", (ItemValueType.Genre, "Drama"), (ItemValueType.Tags, "long"));
        Add(context, "Audio.MusicAlbum", "An album", (ItemValueType.Genre, "Jazz"), (ItemValueType.AlbumArtist, "A band"));
        Add(context, "Audio.Audio", "A song", (ItemValueType.Artist, "A band"), (ItemValueType.AlbumArtist, "A band"));
        Add(context, "Audio.MusicArtist", "A band");
        Add(context, "Genre", "Comedy");
        Add(context, "Genre", "Drama");
        context.SaveChanges();
    }

    public void Dispose()
    {
        // Checked for every list: none reads the library, or every name, again for each row.
        Assert.NotEqual(0, _plans.Checked);
        Assert.Empty(_plans.RepeatedReads);
        _database.Dispose();
    }

    [Fact]
    public void Filters_HaveTheValuesOfTheItems_EachOnce()
    {
        var filters = _repository.GetQueryFiltersLegacy(new InternalItemsQuery { IncludeItemTypes = [BaseItemKind.Movie] });

        Assert.Equal(["COMEDY"], filters.Genres);
        Assert.Equal(["heist"], filters.Tags);
    }

    [Fact]
    public void Names_AreThoseOfTheKindOfItem()
    {
        Assert.Equal(["COMEDY", "Drama"], _repository.GetGenreNames().Order());
        Assert.Equal(["Jazz"], _repository.GetMusicGenreNames());
        Assert.Equal(["Pathé"], _repository.GetStudioNames());
        Assert.Equal(["A band"], _repository.GetAllArtistNames());
    }

    [Fact]
    public void Genres_AreThoseOfTheItems()
    {
        var genres = _repository.GetGenres(new InternalItemsQuery { IncludeItemTypes = [BaseItemKind.Movie], Limit = 10, EnableTotalRecordCount = true });

        Assert.Equal(["Comedy"], genres.Items.Select(genre => genre.Item.Name));
        Assert.Equal(1, genres.TotalRecordCount);
        Assert.Equal(2, genres.Items[0].ItemCounts!.MovieCount);
    }

    [Fact]
    public void Artists_CountEachSongOnce()
    {
        var artists = _repository.GetAllArtists(new InternalItemsQuery { IncludeItemTypes = [BaseItemKind.Audio], Limit = 10 });

        var (artist, counts) = Assert.Single(artists.Items);
        Assert.Equal("A band", artist.Name);
        Assert.Equal(1, counts!.SongCount);
    }

    private static void Add(TesserafinDbContext context, string type, string name, params (ItemValueType Type, string Name)[] values)
    {
        var item = new BaseItemEntity { Id = Guid.NewGuid(), Type = "Tesserafin.Controller.Entities." + type, Name = name, CleanName = name.ToLowerInvariant(), PresentationUniqueKey = type + name };
        context.BaseItems.Add(item);
        foreach (var value in values)
        {
            context.ItemValuesMap.Add(new ItemValueMap
            {
                ItemId = item.Id,
                Item = item,
                ItemValueId = default,
                ItemValue = context.ItemValues.Local.SingleOrDefault(known => known.Type == value.Type && known.Value == value.Name)
                    ?? new ItemValue { ItemValueId = Guid.NewGuid(), Type = value.Type, Value = value.Name, CleanValue = value.Name.ToLowerInvariant() },
            });
        }
    }
}
