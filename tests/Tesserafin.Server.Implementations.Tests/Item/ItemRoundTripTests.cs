using System;
using System.Collections;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Tesserafin.Controller;
using Tesserafin.Controller.Configuration;
using Tesserafin.Controller.Dto;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Entities.Movies;
using Tesserafin.Controller.Library;
using Tesserafin.Data.Enums;
using Tesserafin.Model.Configuration;
using Tesserafin.Model.Entities;
using Tesserafin.Server.Core.Data;
using Tesserafin.Server.Implementations.Item;
using Tesserafin.Server.Implementations.Tests.Data;
using Xunit;

namespace Tesserafin.Server.Implementations.Tests.Item;

/// <summary>
/// An item read back from the database is the item that was saved.
/// </summary>
public sealed class ItemRoundTripTests : IDisposable
{
    private readonly MigratedSqliteDatabase _database = new();
    private readonly WrittenTables _written = new();
    private readonly QueryPlans _plans = new();
    private readonly ItemPersistenceService _writes;
    private readonly BaseItemRepository _reads;

    public ItemRoundTripTests()
    {
        var host = new Mock<IServerApplicationHost>();
        host.Setup(h => h.ReverseVirtualPath(It.IsAny<string>())).Returns((string path) => path);
        host.Setup(h => h.ExpandVirtualPath(It.IsAny<string>())).Returns((string path) => path);
        var configuration = new Mock<IServerConfigurationManager>();
        configuration.Setup(c => c.Configuration).Returns(new ServerConfiguration());
        var services = Mock.Of<IItemReadServices>();
        _writes = new ItemPersistenceService(_database.Factory(_written), host.Object, NullLogger<ItemPersistenceService>.Instance, services);
        _reads = new BaseItemRepository(_database.Factory(_plans), host.Object, new ItemTypeLookup(), configuration.Object, NullLogger<BaseItemRepository>.Instance, services);
    }

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task Images_KeepTheirOrder()
    {
        var movie = new Movie { Id = Guid.NewGuid(), Name = "Film", ImageInfos = Backdrops(0, 12) };

        _writes.SaveItems([movie], TestContext.Current.CancellationToken);
        Assert.Equal(Paths(movie), Paths(Read(movie)));

        // The user moves the last one to the front, then the item is saved with one more.
        movie.ImageInfos = [movie.ImageInfos[^1], .. movie.ImageInfos[..^1]];
        await _writes.SaveImagesAsync(movie.Id, movie.ImageInfos, TestContext.Current.CancellationToken);
        Assert.Equal(Paths(movie), Paths(Read(movie)));

        movie.ImageInfos = [.. movie.ImageInfos, .. Backdrops(12, 1)];
        _writes.SaveItems([movie], TestContext.Current.CancellationToken);
        Assert.Equal(Paths(movie), Paths(Read(movie)));
    }

    [Fact]
    public void SavedAgain_WritesOnlyWhatChanged()
    {
        var trailer = new Trailer { Id = Guid.NewGuid(), Name = "Trailer", Overview = "one", ImageInfos = Backdrops(0, 3), LockedFields = [MetadataField.Name, MetadataField.Cast], TrailerTypes = [TrailerType.LocalTrailer] };
        trailer.SetProviderId(MetadataProvider.Imdb, "tt1");
        trailer.SetProviderId(MetadataProvider.Tmdb, "1");
        _writes.SaveItems([trailer], TestContext.Current.CancellationToken);

        Assert.Empty(Save(trailer));

        trailer.Overview = "two";
        Assert.Equal(["UPDATE BaseItems (Overview)"], Save(trailer));

        trailer.ImageInfos = [trailer.ImageInfos[0], .. Backdrops(7, 1)];
        trailer.LockedFields = [MetadataField.Cast, MetadataField.Genres];
        trailer.TrailerTypes = [TrailerType.ComingSoonToTheaters];
        trailer.SetProviderId(MetadataProvider.Tmdb, "2");
        trailer.ProviderIds.Remove(nameof(MetadataProvider.Imdb));
        Assert.Equal(
            [
                "DELETE BaseItemImageInfos", "DELETE BaseItemMetadataFields", "DELETE BaseItemProviders", "DELETE BaseItemTrailerTypes",
                "INSERT BaseItemMetadataFields", "INSERT BaseItemTrailerTypes",
                "UPDATE BaseItemImageInfos (Path)", "UPDATE BaseItemProviders (ProviderValue)", "UPDATE BaseItems (Data)"
            ],
            Save(trailer));

        var read = Assert.IsType<Trailer>(Read(trailer));
        Assert.Equal("two", read.Overview);
        Assert.Equal(Paths(trailer), Paths(read));
        Assert.Equal(trailer.LockedFields, read.LockedFields.Order());
        Assert.Equal(trailer.TrailerTypes, read.TrailerTypes);
        Assert.Equal(trailer.ProviderIds, read.ProviderIds);
    }

    [Fact]
    public void PartsOfAList_AreReadApart()
    {
        var films = new[] { "a", "b", "c" }.Select(name => new Movie { Id = Guid.NewGuid(), Name = name, ImageInfos = Backdrops(0, 3), ProviderIds = new() { ["Imdb"] = "tt" + name, ["Tmdb"] = name } }).ToArray();
        _writes.SaveItems(films, TestContext.Current.CancellationToken);

        var list = _reads.GetItemList(new InternalItemsQuery { IncludeItemTypes = [BaseItemKind.Movie], OrderBy = [(ItemSortBy.SortName, SortOrder.Descending)], Limit = 2 });

        Assert.Equal(["c", "b"], list.Select(film => film.Name));
        Assert.All(list, film => Assert.Equal(["Imdb", "Tmdb"], film.ProviderIds.Keys.Order()));
        Assert.All(list, film => Assert.Equal(Paths(films[0]), Paths(film)));
        // In one statement, a film would come back once for each pair of image and external id.
        Assert.DoesNotContain(_plans.Reads, read => read.Contains("LEFT-JOIN", StringComparison.Ordinal));
    }

    [Fact]
    public void ItemReadWithoutItsParts_IsNotSaved()
    {
        var movie = new Movie { Id = Guid.NewGuid(), Name = "Film", ImageInfos = Backdrops(0, 1), LockedFields = [MetadataField.Name] };
        movie.SetProviderId(MetadataProvider.Imdb, "tt1");
        _writes.SaveItems([movie], TestContext.Current.CancellationToken);

        var part = Assert.Single(_reads.GetItemList(new InternalItemsQuery { ItemIds = [movie.Id], DtoOptions = new DtoOptions(false) { EnableImages = false } }));
        Assert.Equal(ItemParts.ProviderIds | ItemParts.LockedFields | ItemParts.Images, part.PartsLeftOut);
        Assert.Throws<InvalidOperationException>(() => _writes.SaveItems([part], TestContext.Current.CancellationToken));

        var whole = Read(movie);
        Assert.Equal(ItemParts.None, whole.PartsLeftOut);
        Assert.Equal("tt1", whole.GetProviderId(MetadataProvider.Imdb));
        Assert.Equal([MetadataField.Name], whole.LockedFields);
        Assert.Single(whole.ImageInfos);
        _writes.SaveItems([whole], TestContext.Current.CancellationToken);
    }

    // Tasks read the items of a kind, or of a library, then save what they change.
    [Theory]
    [MemberData(nameof(Kinds))]
    public void ItemReadByKind_IsSaved(BaseItemKind kind)
    {
        var item = (BaseItem)Activator.CreateInstance(TypeOf(kind))!;
        item.Id = Guid.NewGuid();
        item.Name = "Item";
        _writes.SaveItems([item], TestContext.Current.CancellationToken);

        foreach (var query in new[] { new InternalItemsQuery { IncludeItemTypes = [kind] }, new InternalItemsQuery { ItemIds = [item.Id] } })
        {
            var read = Assert.Single(_reads.GetItemList(query));
            _writes.SaveItems([read], TestContext.Current.CancellationToken);
        }
    }

    public static TheoryData<BaseItemKind> Kinds() => new(new ItemTypeLookup().BaseItemKindNames.Keys.Where(kind => !TypeOf(kind).IsAbstract));

    private static Type TypeOf(BaseItemKind kind) => BaseItemMapper.GetType(new ItemTypeLookup().BaseItemKindNames[kind])!;

    private string[] Save(BaseItem item)
    {
        _written.Clear();
        _writes.SaveItems([item], TestContext.Current.CancellationToken);
        return _written.Order(StringComparer.Ordinal).ToArray();
    }

    private static ItemImageInfo[] Backdrops(int first, int count)
        => Enumerable.Range(first, count)
            .Select(i => new ItemImageInfo { Path = $"/backdrop{i}.jpg", Type = ImageType.Backdrop, DateModified = DateTime.UnixEpoch })
            .ToArray();

    private static string[] Paths(BaseItem item) => item.ImageInfos.Select(image => image.Path).ToArray();

    private BaseItem Read(BaseItem item) => _reads.RetrieveItem(item.Id)!;

    /// <summary>
    /// The statements that changed the database, with the columns an update sets.
    /// </summary>
    private sealed class WrittenTables : DbCommandInterceptor, IEnumerable<string>
    {
        private readonly List<string> _statements = [];

        public void Clear() => _statements.Clear();

        public IEnumerator<string> GetEnumerator() => _statements.GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
        {
            foreach (System.Text.RegularExpressions.Match match in Regex.Matches(command.CommandText, "(INSERT|UPDATE|DELETE)(?: INTO| FROM)? \"(\\w+)\"(?: SET (.+))?"))
            {
                var columns = string.Join(", ", Regex.Matches(match.Groups[3].Value, "\"(\\w+)\"").Select(column => column.Groups[1].Value));
                _statements.Add($"{match.Groups[1].Value} {match.Groups[2].Value}{(columns.Length == 0 ? string.Empty : $" ({columns})")}");
            }

            return result;
        }
    }
}
