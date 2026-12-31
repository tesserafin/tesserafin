using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Tesserafin.Controller.Collections;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Entities.Movies;
using Tesserafin.Controller.Entities.TV;
using Tesserafin.Data.Entities;
using Tesserafin.Data.Enums;
using Tesserafin.Database.Implementations;
using Tesserafin.Database.Providers.Sqlite;
using Tesserafin.Model.Entities;
using Tesserafin.Model.Globalization;
using Tesserafin.Server.Core.Library;
using Xunit;

namespace Tesserafin.Server.Implementations.Tests.Library;

public sealed class TrackPreferencesTests : IDisposable
{
    private readonly Mock<ILocalizationManager> _localization = new();
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly User _viewer = new("viewer");
    private readonly User _other = new("other");
    private readonly Guid _series = Guid.NewGuid();
    private readonly Episode _episode;
    private readonly Mock<ICollectionManager> _collections = new();
    private readonly IDbContextFactory<TesserafinDbContext> _factory;

    public TrackPreferencesTests()
    {
        _episode = new Episode { SeriesId = _series };
        _connection.Open();
        var options = new DbContextOptionsBuilder<TesserafinDbContext>()
            .UseSqlite(_connection, o => o.MigrationsAssembly(typeof(SqliteDatabaseProvider).Assembly))
            .Options;
        var factory = new Mock<IDbContextFactory<TesserafinDbContext>>();
        factory.Setup(f => f.CreateDbContext()).Returns(() => new TesserafinDbContext(
            options,
            NullLogger<TesserafinDbContext>.Instance,
            new SqliteDatabaseProvider(null!, NullLogger<SqliteDatabaseProvider>.Instance)));
        _factory = factory.Object;
        using var db = _factory.CreateDbContext();
        db.Database.Migrate();
        db.Users.AddRange(_viewer, _other);
        db.BaseItems.Add(new BaseItemEntity { Id = _series, Type = "Series" });
        db.SaveChanges();
    }

    private TrackPreferences Store() => new(_factory, _localization.Object, new Lazy<ICollectionManager>(_collections.Object));

    [Fact]
    public void AChoiceIsKeptForTheSagaOfAFilmAndNotForAFilmThatHasNone()
    {
        var saga = new BoxSet { Id = Guid.NewGuid() };
        Movie[] films = [new() { Id = Guid.NewGuid() }, new() { Id = Guid.NewGuid() }, new() { Id = Guid.NewGuid() }];
        _collections.Setup(c => c.GetSaga(It.IsIn(films[0], films[1]))).Returns(saga);
        using (var db = _factory.CreateDbContext())
        {
            db.BaseItems.Add(new BaseItemEntity { Id = saga.Id, Type = "BoxSet" });
            db.SaveChanges();
        }

        static MediaStream Audio(int index, string language) => new() { Type = MediaStreamType.Audio, Index = index, Language = language };
        var store = Store();
        Assert.True(store.Set(_viewer, films[0], MediaStreamType.Audio, 1, [Audio(1, "fra")]));
        Assert.False(store.Set(_viewer, films[2], MediaStreamType.Audio, 1, [Audio(1, "eng")]));

        MediaStream[] both = [Audio(3, "eng"), Audio(4, "fra")];
        Assert.Equal(4, store.Resolve(_viewer, films[1], both).Audio);
        Assert.Equal(default, store.Resolve(_viewer, films[2], both));
        Assert.False(store.Set(_viewer, new Trailer { Id = Guid.NewGuid() }, MediaStreamType.Audio, 1, [Audio(1, "fra")]));
    }

    [Fact]
    public void ChoicesMadeBeforeTheSagasAreKept()
    {
        using var db = _factory.CreateDbContext();
        var migrator = db.GetService<IMigrator>();
        migrator.Migrate("20261230183635_DetectedIntros");
        db.Database.ExecuteSql($"INSERT INTO SeriesTrackPreferences (UserId, SeriesId, IsSubtitle, Language, IsForced, IsHearingImpaired) VALUES ({_viewer.Id}, {_series}, 0, 'fra', 0, 0)");
        migrator.Migrate();

        MediaStream[] both = [new() { Index = 1, Language = "eng", Type = MediaStreamType.Audio }, new() { Index = 2, Language = "fra", Type = MediaStreamType.Audio }];
        Assert.Equal(2, Store().Resolve(_viewer, _episode, both).Audio);

        // And when one goes back.
        migrator.Migrate("20261230183635_DetectedIntros");
        Assert.Equal("fra", db.Database.SqlQuery<string>($"SELECT Language AS Value FROM SeriesTrackPreferences WHERE SeriesId = {_series}").Single());
    }

    [Fact]
    public void FirstChoicesMadeAtTheSameTimeAreAllAccepted()
    {
        var store = Store();
        MediaStream[] streams = [.. Enumerable.Range(0, 32).Select(index => new MediaStream { Index = index, Language = "fra", Type = MediaStreamType.Audio })];
        Parallel.ForEach(streams, stream => Assert.True(store.Set(_viewer, _episode, MediaStreamType.Audio, stream.Index, streams)));
        using var db = _factory.CreateDbContext();
        Assert.Single(db.TrackPreferences);
    }

    [Fact]
    public void ChoicesSurviveReloadAndMissingTracksWithoutLeakingAcrossViewersOrSeries()
    {
        var store = Store();
        MediaStream[] original = [new() { Index = 8, Language = "fra", Type = MediaStreamType.Audio }];
        Assert.True(store.Set(_viewer, _episode, MediaStreamType.Audio, 8, original));
        Assert.True(store.Set(_viewer, _episode, MediaStreamType.Subtitle, -1, original));

        var reloaded = Store();
        MediaStream[] missing = [new() { Index = 8, Language = "eng", Type = MediaStreamType.Audio }];
        Assert.Null(reloaded.Resolve(_viewer, _episode, missing).Audio);
        MediaStream[] next = [new() { Index = 0, Language = "FRA", Type = MediaStreamType.Audio }];
        var resolved = reloaded.Resolve(_viewer, _episode, next);
        Assert.Equal(0, resolved.Audio);
        Assert.Equal(-1, resolved.Subtitle);
        Assert.Equal(default, reloaded.Resolve(_other, _episode, original));
        Assert.Equal(default, reloaded.Resolve(_viewer, new Episode { SeriesId = Guid.NewGuid() }, original));

        _viewer.RememberAudioSelections = false;
        _viewer.SubtitleMode = SubtitlePlaybackMode.None;
        Assert.Equal(default, reloaded.Resolve(_viewer, _episode, next));
        Assert.False(store.Set(_viewer, _episode, MediaStreamType.Audio, 8, original));
    }

    [Fact]
    public void InvalidSelectionsDoNotOverwriteTheSavedRoleAndClearingIsIdempotent()
    {
        var store = Store();
        const MediaStreamType subtitle = MediaStreamType.Subtitle;
        MediaStream[] streams =
        [
            new() { Type = subtitle, Language = "eng", Index = 1, IsHearingImpaired = true },
            new() { Type = subtitle, Language = "und", Index = 2 }
        ];
        Assert.True(store.Set(_viewer, _episode, subtitle, 1, streams));
        Assert.False(store.Set(_viewer, _episode, subtitle, 2, streams));
        Assert.False(store.Set(_viewer, _episode, subtitle, 9, streams));
        Assert.False(store.Set(_viewer, _episode, MediaStreamType.Audio, 1, streams));
        Assert.False(store.Set(_viewer, _episode, MediaStreamType.Audio, -1, streams));
        MediaStream[] next =
        [
            new() { Type = subtitle, Language = "eng", Index = 1 },
            new() { Type = subtitle, Language = "eng", Index = 3, IsHearingImpaired = true, IsForced = true },
            new() { Type = subtitle, Language = "eng", Index = 4, IsHearingImpaired = true }
        ];
        Assert.Equal(4, store.Resolve(_viewer, _episode, next).Subtitle);
        Assert.True(store.Set(_viewer, _episode, subtitle, null, next));
        Assert.True(store.Set(_viewer, _episode, subtitle, null, next));
        Assert.Null(store.Resolve(_viewer, _episode, next).Subtitle);
    }

    [Fact]
    public void AudioMatchesLanguageAliasesButKeepsRegionalAndUnknownCodesDistinct()
    {
        var french = new CultureDto("French", "French", "fr", ["fra", "fre"]);
        foreach (var code in new[] { "fr", "fra", "fre" })
        {
            _localization.Setup(manager => manager.FindLanguageInfo(code)).Returns(french);
        }

        var store = Store();
        static MediaStream Audio(int index, string language) => new() { Type = MediaStreamType.Audio, Index = index, Language = language };

        Assert.True(store.Set(_viewer, _episode, MediaStreamType.Audio, 1, [Audio(1, " fr ")]));
        Assert.Equal(7, store.Resolve(_viewer, _episode, [Audio(1, "eng"), Audio(7, "fre")]).Audio);
        Assert.Equal(4, store.Resolve(_viewer, _episode, [Audio(4, "fra")]).Audio);
        Assert.True(store.Set(_viewer, _episode, MediaStreamType.Audio, 1, [Audio(1, "pt-BR")]));
        Assert.Null(store.Resolve(_viewer, _episode, [Audio(1, "pt-PT"), Audio(2, "por")]).Audio);
        Assert.True(store.Set(_viewer, _episode, MediaStreamType.Audio, 1, [Audio(1, "qaa")]));
        Assert.Equal(5, store.Resolve(_viewer, _episode, [Audio(1, "qab"), Audio(5, "QAA")]).Audio);
    }

    public void Dispose() => _connection.Dispose();
}
