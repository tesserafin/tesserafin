using System;
using System.Collections.Concurrent;
using System.Data.Common;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Tesserafin.Controller.Collections;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Entities.Audio;
using Tesserafin.Controller.Entities.Movies;
using Tesserafin.Controller.Entities.TV;
using Tesserafin.Controller.Library;
using Tesserafin.Controller.Persistence;
using Tesserafin.Controller.Playlists;
using Tesserafin.Controller.Trickplay;
using Tesserafin.Data.Entities;
using Tesserafin.Data.Enums;
using Tesserafin.Database.Implementations;
using Tesserafin.Model.Entities;
using Tesserafin.Model.Playlists;
using Tesserafin.Model.Tasks;
using Xunit;

namespace Tesserafin.Server.Integration.Tests;

/// <summary>
/// A server with a library that has enough items of each kind, each with parents, credits and links of its own.
/// </summary>
public sealed class LibraryPagesFactory : TesserafinApplicationFactory, IAsyncLifetime
{
    private const int Count = 13;

    private readonly RequestStatements _statements = new();
    private readonly string _directory = Directory.CreateTempSubdirectory("page-statements-").FullName;
    private string _token = string.Empty;

    public ConcurrentQueue<string> Statements => _statements.Texts;

    public HttpClient CreateSignedInClient()
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.AddAuthHeader(_token);
        return client;
    }

    public async ValueTask InitializeAsync()
    {
        using (var client = CreateClient())
        {
            _token = await AuthHelper.CompleteStartupAsync(client);
        }

        using var admin = CreateSignedInClient();
        using var added = await admin.PostAsJsonAsync($"Library/VirtualFolders?name=all&refreshLibrary=false&paths={Uri.EscapeDataString(_directory)}", new { });
        added.EnsureSuccessStatusCode();
        var userId = (await AuthHelper.GetUserDtoAsync(admin)).Id;

        // The items below have no file: they come after the scan that the library of the collections starts.
        var collections = Services.GetRequiredService<ICollectionManager>();
        var start = DateTime.UtcNow;
        await collections.GetCollectionsFolder(true);
        var scan = Services.GetRequiredService<ITaskManager>().ScheduledTasks.Single(task => task.ScheduledTask.Key == "RefreshLibrary");
        using (var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(60)))
        {
            while (scan.State != TaskState.Idle || !(scan.LastExecutionResult?.EndTimeUtc >= start))
            {
                await Task.Delay(50, deadline.Token);
            }
        }

        var library = Services.GetRequiredService<ILibraryManager>();
        var folder = Add(new Folder(), "all", library.RootFolder);
        library.GetUserRootFolder().Children.OfType<CollectionFolder>().Single(child => child.Name == "all").PhysicalFolderIds = [folder.Id];
        for (var i = 0; i < Count; i++)
        {
            await AddFilmAsync(folder, i);
            AddEpisode(folder, i);
            AddSong(folder, i);
        }

        foreach (var (film, i) in library.GetItemList(new InternalItemsQuery { IncludeItemTypes = [BaseItemKind.Movie] }).Select((film, i) => (film, i)))
        {
            await Services.GetRequiredService<IPlaylistManager>().CreatePlaylist(new PlaylistCreationRequest { Name = $"Playlist {i:00}", ItemIdList = [film.Id], UserId = userId, MediaType = MediaType.Video });
            await collections.CreateCollectionAsync(new CollectionCreationOptions { Name = $"Collection {i:00}", ItemIdList = [film.Id.ToString()] });
        }
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureServices(services => services
            .AddHttpContextAccessor()
            .ConfigureDbContext<TesserafinDbContext>(options => options.AddInterceptors(_statements)));
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, true);
        }
    }

    private async Task AddFilmAsync(Folder folder, int i)
    {
        var film = Add(new Movie { Genres = [$"Genre {i:00}"], Studios = [$"Studio {i:00}"], LocalAlternateVersions = [$"film {i} 4K"] }, $"Film {i:00}", folder);
        Add(new Movie { PrimaryVersionId = film.Id }, $"Film {i:00} 4K", folder);
        Name<Genre>($"Genre {i:00}");
        Name<Studio>($"Studio {i:00}");
        await Services.GetRequiredService<IItemPeopleCommands>().UpdateAsync(film, [new PersonInfo { Name = $"Person {i:00}", Type = PersonKind.Actor }], CancellationToken.None);
        Services.GetRequiredService<IChapterRepository>().SaveChapters(film.Id, [new ChapterInfo { Name = "Chapter" }]);
        await Services.GetRequiredService<ITrickplayManager>().SaveTrickplayInfo(new TrickplayInfo { ItemId = film.Id, Width = 320, Height = 180, TileWidth = 10, TileHeight = 10, ThumbnailCount = 1, Interval = 1000, Bandwidth = 1 });
    }

    private void AddEpisode(Folder folder, int i)
    {
        var series = Add(new Series(), $"Series {i:00}", folder);
        var season = Add(new Season { SeriesId = series.Id, SeriesName = series.Name, SeriesPresentationUniqueKey = series.PresentationUniqueKey, IndexNumber = 1 }, $"Season {i:00}", series);
        Add(new Episode { SeriesId = series.Id, SeasonId = season.Id, SeriesName = series.Name, SeriesPresentationUniqueKey = series.PresentationUniqueKey, ParentIndexNumber = 1, IndexNumber = 1 }, $"Episode {i:00}", season);
    }

    private void AddSong(Folder folder, int i)
    {
        var artist = $"Artist {i:00}";
        Name<MusicArtist>(artist);
        var album = Add(new MusicAlbum { AlbumArtists = [artist], Artists = [artist] }, $"Album {i:00}", folder);
        Add(new Audio { Album = album.Name, AlbumArtists = [artist], Artists = [artist] }, $"Song {i:00}", album);
    }

    private T Add<T>(T item, string name, Folder parent)
        where T : BaseItem
    {
        item.Id = Guid.NewGuid();
        item.Name = name;
        item.Path = Path.Combine(_directory, item.Id.ToString("N"));
        item.ParentId = parent.Id;
        item.DateCreated = item.DateModified = DateTime.UtcNow;
        item.ImageInfos = [new ItemImageInfo { Path = item.Path + ".jpg", Type = ImageType.Primary, DateModified = DateTime.UtcNow, Width = 200, Height = 300 }];
        item.PresentationUniqueKey = item.CreatePresentationUniqueKey();
        Services.GetRequiredService<IItemWriteCommands>().CreateItems([item], parent, CancellationToken.None);
        return item;
    }

    private void Name<T>(string name)
        where T : BaseItem, IItemByName, new()
        => Services.GetRequiredService<IItemWriteCommands>().GetOrCreateNamedItem<T>(name, CancellationToken.None);

    /// <summary>
    /// Keeps the reads made for a request; those of the tasks in the background do not belong to the page.
    /// </summary>
    private sealed class RequestStatements : DbCommandInterceptor
    {
        private readonly HttpContextAccessor _request = new();

        public ConcurrentQueue<string> Texts { get; } = new();

        public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
        {
            Add(command);
            return result;
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Add(command);
            return new(result);
        }

        private void Add(DbCommand command)
        {
            if (_request.HttpContext is not null)
            {
                Texts.Enqueue(command.CommandText);
            }
        }
    }
}
