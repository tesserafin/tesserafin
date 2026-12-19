using System;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Tesserafin.Data.Entities;
using Tesserafin.Data.Enums;
using Tesserafin.Database.Implementations;
using Tesserafin.Database.Implementations.Locking;
using Tesserafin.Database.Providers.Sqlite;
using Tesserafin.Model.Entities;
using Tesserafin.Model.Globalization;
using Tesserafin.Server.Core.Library;
using Xunit;

namespace Tesserafin.Server.Implementations.Tests.Library;

public sealed class SeriesTrackPreferencesTests : IDisposable
{
    private readonly Mock<ILocalizationManager> _localization = new();
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly User _viewer = new("viewer", "auth", "reset");
    private readonly User _other = new("other", "auth", "reset");
    private readonly Guid _series = Guid.NewGuid();
    private readonly IDbContextFactory<TesserafinDbContext> _factory;

    public SeriesTrackPreferencesTests()
    {
        _connection.Open();
        var options = new DbContextOptionsBuilder<TesserafinDbContext>()
            .UseSqlite(_connection, o => o.MigrationsAssembly(typeof(SqliteDatabaseProvider).Assembly))
            .Options;
        var factory = new Mock<IDbContextFactory<TesserafinDbContext>>();
        factory.Setup(f => f.CreateDbContext()).Returns(() => new TesserafinDbContext(
            options,
            NullLogger<TesserafinDbContext>.Instance,
            new SqliteDatabaseProvider(null!, NullLogger<SqliteDatabaseProvider>.Instance),
            new NoLockBehavior(NullLogger<NoLockBehavior>.Instance)));
        _factory = factory.Object;
        using var db = _factory.CreateDbContext();
        db.Database.Migrate();
        db.Users.AddRange(_viewer, _other);
        db.BaseItems.Add(new BaseItemEntity { Id = _series, Type = "Series" });
        db.SaveChanges();
    }

    [Fact]
    public void ChoicesSurviveReloadAndMissingTracksWithoutLeakingAcrossViewersOrSeries()
    {
        var store = new SeriesTrackPreferences(_factory, _localization.Object);
        MediaStream[] original = [new() { Index = 8, Language = "fra", Type = MediaStreamType.Audio }];
        Assert.True(store.Set(_viewer, _series, MediaStreamType.Audio, 8, original));
        Assert.True(store.Set(_viewer, _series, MediaStreamType.Subtitle, -1, original));

        var reloaded = new SeriesTrackPreferences(_factory, _localization.Object);
        MediaStream[] missing = [new() { Index = 8, Language = "eng", Type = MediaStreamType.Audio }];
        Assert.Null(reloaded.Resolve(_viewer, _series, missing).Audio);
        MediaStream[] next = [new() { Index = 0, Language = "FRA", Type = MediaStreamType.Audio }];
        var resolved = reloaded.Resolve(_viewer, _series, next);
        Assert.Equal(0, resolved.Audio);
        Assert.Equal(-1, resolved.Subtitle);
        Assert.Equal(default, reloaded.Resolve(_other, _series, original));
        Assert.Equal(default, reloaded.Resolve(_viewer, Guid.NewGuid(), original));

        _viewer.RememberAudioSelections = false;
        _viewer.SubtitleMode = SubtitlePlaybackMode.None;
        Assert.Equal(default, reloaded.Resolve(_viewer, _series, next));
        Assert.False(store.Set(_viewer, _series, MediaStreamType.Audio, 8, original));
    }

    [Fact]
    public void InvalidSelectionsDoNotOverwriteTheSavedRoleAndClearingIsIdempotent()
    {
        var store = new SeriesTrackPreferences(_factory, _localization.Object);
        const MediaStreamType subtitle = MediaStreamType.Subtitle;
        MediaStream[] streams =
        [
            new() { Type = subtitle, Language = "eng", Index = 1, IsHearingImpaired = true },
            new() { Type = subtitle, Language = "und", Index = 2 }
        ];
        Assert.True(store.Set(_viewer, _series, subtitle, 1, streams));
        Assert.False(store.Set(_viewer, _series, subtitle, 2, streams));
        Assert.False(store.Set(_viewer, _series, subtitle, 9, streams));
        Assert.False(store.Set(_viewer, _series, MediaStreamType.Audio, 1, streams));
        Assert.False(store.Set(_viewer, _series, MediaStreamType.Audio, -1, streams));
        MediaStream[] next =
        [
            new() { Type = subtitle, Language = "eng", Index = 1 },
            new() { Type = subtitle, Language = "eng", Index = 3, IsHearingImpaired = true, IsForced = true },
            new() { Type = subtitle, Language = "eng", Index = 4, IsHearingImpaired = true }
        ];
        Assert.Equal(4, store.Resolve(_viewer, _series, next).Subtitle);
        Assert.True(store.Set(_viewer, _series, subtitle, null, next));
        Assert.True(store.Set(_viewer, _series, subtitle, null, next));
        Assert.Null(store.Resolve(_viewer, _series, next).Subtitle);
    }

    [Fact]
    public void AudioMatchesLanguageAliasesButKeepsRegionalAndUnknownCodesDistinct()
    {
        var french = new CultureDto("French", "French", "fr", ["fra", "fre"]);
        foreach (var code in new[] { "fr", "fra", "fre" })
        {
            _localization.Setup(manager => manager.FindLanguageInfo(code)).Returns(french);
        }

        var store = new SeriesTrackPreferences(_factory, _localization.Object);
        static MediaStream Audio(int index, string language) => new() { Type = MediaStreamType.Audio, Index = index, Language = language };

        Assert.True(store.Set(_viewer, _series, MediaStreamType.Audio, 1, [Audio(1, " fr ")]));
        Assert.Equal(7, store.Resolve(_viewer, _series, [Audio(1, "eng"), Audio(7, "fre")]).Audio);
        Assert.Equal(4, store.Resolve(_viewer, _series, [Audio(4, "fra")]).Audio);
        Assert.True(store.Set(_viewer, _series, MediaStreamType.Audio, 1, [Audio(1, "pt-BR")]));
        Assert.Null(store.Resolve(_viewer, _series, [Audio(1, "pt-PT"), Audio(2, "por")]).Audio);
        Assert.True(store.Set(_viewer, _series, MediaStreamType.Audio, 1, [Audio(1, "qaa")]));
        Assert.Equal(5, store.Resolve(_viewer, _series, [Audio(1, "qab"), Audio(5, "QAA")]).Audio);
    }

    public void Dispose() => _connection.Dispose();
}
