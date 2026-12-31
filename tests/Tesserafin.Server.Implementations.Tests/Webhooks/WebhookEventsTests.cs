using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Entities.Movies;
using Tesserafin.Controller.Entities.TV;
using Tesserafin.Controller.Library;
using Tesserafin.Controller.Session;
using Tesserafin.Controller.Webhooks;
using Tesserafin.Data.Entities;
using Tesserafin.Data.Enums;
using Tesserafin.Model.Dto;
using Tesserafin.Model.Entities;
using Tesserafin.Server.Implementations.Webhooks;
using Xunit;

namespace Tesserafin.Server.Implementations.Tests.Webhooks;

/// <summary>
/// What is worth a message, and what it says.
/// </summary>
public sealed class WebhookEventsTests
{
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    private readonly List<(string Type, JsonElement Data)> _sent = [];
    private readonly Mock<IWebhookManager> _webhooks = new();

    public WebhookEventsTests()
        => _webhooks.Setup(webhooks => webhooks.SendAsync(It.IsAny<string>(), It.IsAny<object>()))
            .Callback((string type, object data) => _sent.Add((type, JsonSerializer.SerializeToElement(data, _json))))
            .Returns(Task.CompletedTask);

    [Fact]
    public async Task Playback_IsToldWhenItChanges_NotAtEachReport()
    {
        var events = new WebhookPlaybackEvents(_webhooks.Object);

        await events.OnEvent(Playing<PlaybackStartEventArgs>(0));
        await events.OnEvent(Playing<PlaybackProgressEventArgs>(10));
        await events.OnEvent(Playing<PlaybackProgressEventArgs>(20, paused: true));
        await events.OnEvent(Playing<PlaybackProgressEventArgs>(20, paused: true));
        await events.OnEvent(Playing<PlaybackProgressEventArgs>(20, automated: true));
        await events.OnEvent(Playing<PlaybackProgressEventArgs>(20));
        await events.OnEvent(Playing<PlaybackProgressEventArgs>(30));
        var stop = Playing<PlaybackStopEventArgs>(2400);
        stop.PlayedToCompletion = true;
        await events.OnEvent(stop);

        // A report that comes after the end, or after a restart of the server, starts nothing.
        await events.OnEvent(Playing<PlaybackProgressEventArgs>(30, paused: true));

        Assert.Equal(["playback.started", "playback.paused", "playback.resumed", "playback.stopped"], _sent.Select(message => message.Type));
        Assert.Equal([0, 20, 20, 2400], _sent.Select(message => message.Data.GetProperty("positionSeconds").GetInt32()));
        var last = _sent[^1].Data;
        Assert.True(last.GetProperty("finished").GetBoolean());
        Assert.Equal("Alice", last.GetProperty("user").GetProperty("name").GetString());
        Assert.Equal("Living room", last.GetProperty("device").GetProperty("name").GetString());
        var item = last.GetProperty("item");
        Assert.Equal(
            ("Episode", "Pilot", "Series", 1, 2, 2400),
            (item.GetProperty("type").GetString(), item.GetProperty("name").GetString(), item.GetProperty("series").GetString(), item.GetProperty("season").GetInt32(), item.GetProperty("episode").GetInt32(), item.GetProperty("durationSeconds").GetInt32()));
    }

    [Fact]
    public async Task Playback_OfTheMusicOfAPage_IsNotTold()
    {
        var events = new WebhookPlaybackEvents(_webhooks.Object);
        var theme = Playing<PlaybackStartEventArgs>(0);
        theme.Item = new Video { ExtraType = ExtraType.ThemeVideo };

        await events.OnEvent(theme);

        Assert.Empty(_sent);
    }

    [Fact]
    public async Task Library_TellsOnceWhatItHasGained_WhenItIsQuiet()
    {
        var changes = new Changes();
        var library = new Dictionary<Guid, BaseItem>();
        var lookup = new Mock<IItemLookupService>();
        lookup.Setup(items => items.GetItemsById(It.IsAny<IReadOnlyCollection<Guid>>()))
            .Returns((IReadOnlyCollection<Guid> ids) => library.Where(item => ids.Contains(item.Key)).ToDictionary());
        var time = new TimerTimeProvider();
        using var events = new WebhookLibraryEvents(changes, lookup.Object, _webhooks.Object, time, NullLogger<WebhookLibraryEvents>.Instance);
        await events.StartAsync(TestContext.Current.CancellationToken);

        for (var number = 1; number <= WebhookLibraryEvents.MaxNamed + 10; number++)
        {
            Add(new Episode { Name = $"Episode {number}", SeriesName = "Series", ParentIndexNumber = 1, IndexNumber = number });
        }

        Add(new Season { Name = "Season 1" });
        Add(new Movie { Name = "Trailer", ExtraType = ExtraType.Trailer });
        time.Advance(WebhookLibraryEvents.Quiet - TimeSpan.FromSeconds(1));
        changes.Update(library.Values.First());
        time.Advance(WebhookLibraryEvents.Quiet - TimeSpan.FromSeconds(1));
        Assert.Empty(_sent);

        time.Advance(TimeSpan.FromSeconds(1));
        var (type, data) = Assert.Single(_sent);
        Assert.Equal("library.added", type);
        Assert.Equal(WebhookLibraryEvents.MaxNamed + 10, data.GetProperty("total").GetInt32());
        Assert.Equal(WebhookLibraryEvents.MaxNamed, data.GetProperty("items").GetArrayLength());

        // During a scan that never stops, the first one does not wait for the last.
        for (var waited = TimeSpan.Zero; waited < WebhookLibraryEvents.MaxWait; waited += TimeSpan.FromSeconds(30))
        {
            Assert.Single(_sent);
            Add(new Movie { Name = "Film" });
            time.Advance(TimeSpan.FromSeconds(30));
        }

        Assert.Equal(2, _sent.Count);

        void Add(BaseItem item)
        {
            item.Id = Guid.NewGuid();
            item.Path = "/media/" + item.Id;
            library[item.Id] = item;
            changes.Add(item);
        }
    }

    private static T Playing<T>(int seconds, bool paused = false, bool automated = false)
        where T : PlaybackProgressEventArgs, new()
        => new()
        {
            Session = new SessionInfo(Mock.Of<ISessionManager>(), NullLogger.Instance) { Id = "session" },
            Users = [new User("Alice")],
            DeviceId = "tv",
            DeviceName = "Living room",
            ClientName = "Tesserafin Web",
            IsPaused = paused,
            IsAutomated = automated,
            PlaybackPositionTicks = TimeSpan.FromSeconds(seconds).Ticks,
            MediaInfo = new BaseItemDto
            {
                Type = BaseItemKind.Episode,
                Name = "Pilot",
                SeriesName = "Series",
                ParentIndexNumber = 1,
                IndexNumber = 2,
                RunTimeTicks = TimeSpan.FromMinutes(40).Ticks
            }
        };

    private sealed class Changes : IItemChangeEvents
    {
        public event EventHandler<ItemChangeEventArgs>? ItemAdded;

        public event EventHandler<ItemChangeEventArgs>? ItemUpdated;

        public event EventHandler<ItemChangeEventArgs>? ItemRemoved
        {
            add { }
            remove { }
        }

        public void Add(BaseItem item) => ItemAdded?.Invoke(this, new ItemChangeEventArgs { Item = item });

        public void Update(BaseItem item) => ItemUpdated?.Invoke(this, new ItemChangeEventArgs { Item = item });
    }
}
