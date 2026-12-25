using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Entities.Audio;
using Tesserafin.Controller.Entities.Movies;
using Tesserafin.Controller.Entities.TV;
using Tesserafin.Controller.Library;
using Tesserafin.Controller.Persistence;
using Tesserafin.Model.Entities;

namespace Tesserafin.Server.Integration.Tests.EndToEnd;

/// <summary>
/// Saves a playable item and its media streams in the booted server's own database, through the calls a
/// library scan ends with (<see cref="IItemWriteCommands.CreateItems"/> and
/// <see cref="IMediaStreamRepository.SaveMediaStreams"/>). From there on the item takes the same paths as
/// a scanned one. The scan itself, and the probe of a file these tests have just made, are left out:
/// both are slow, and other tests cover them.
/// </summary>
public static class LibraryItemSeeder
{
    /// <summary>
    /// Creates, persists, and registers a single-source <see cref="Movie"/> item for
    /// <paramref name="mediaPath"/>.
    /// </summary>
    /// <param name="writes">The real, DI-resolved library manager.</param>
    /// <param name="mediaStreamRepository">The real, DI-resolved media stream repository.</param>
    /// <param name="mediaPath">The real file on disk to register.</param>
    /// <param name="container">The container of <paramref name="mediaPath"/> (for example <c>"mp4"</c>).</param>
    /// <param name="streams">The real, known media streams describing <paramref name="mediaPath"/>.</param>
    /// <param name="name">The item's display name.</param>
    /// <param name="runTimeTicks">The duration of <paramref name="mediaPath"/>.</param>
    /// <param name="tags">The item's tags, for a test that restricts a user by tag.</param>
    /// <param name="parentId">The folder the item is in, for a test that restricts a user by library.</param>
    /// <param name="configure">Anything else a test wants the item to carry before it is saved.</param>
    /// <param name="kind">
    /// What the item is. <see cref="SeededVideoKind.Episode"/> by default seeds an episode of its own new
    /// series (the series takes <paramref name="parentId"/>); <see cref="SeededVideoKind.HomeVideo"/> seeds
    /// a plain <see cref="Video"/>. <paramref name="configure"/> applies to a film only.
    /// </param>
    /// <param name="episodeSeries">Existing series for a subsequent episode.</param>
    /// <param name="seasonNumber">Episode season number.</param>
    /// <param name="episodeNumber">Episode number within the season.</param>
    /// <returns>The new item's id.</returns>
    public static Guid SeedVideo(
        IItemWriteCommands writes,
        IMediaStreamRepository mediaStreamRepository,
        string mediaPath,
        string container,
        IReadOnlyList<MediaStream> streams,
        string name = "End-to-End Fixture",
        long runTimeTicks = EndToEndMediaFixtures.DurationTicks,
        string[]? tags = null,
        Guid parentId = default,
        Action<Movie>? configure = null,
        SeededVideoKind kind = SeededVideoKind.Film,
        Series? episodeSeries = null,
        int seasonNumber = 1,
        int episodeNumber = 1)
    {
        ArgumentNullException.ThrowIfNull(writes);
        ArgumentNullException.ThrowIfNull(mediaStreamRepository);
        ArgumentNullException.ThrowIfNull(streams);

        var movie = Fill(kind switch
        {
            SeededVideoKind.Film => new Movie(),
            SeededVideoKind.Episode => new Episode(),
            SeededVideoKind.MusicVideo => new MusicVideo(),
            _ => new Video(),
        });
        if (movie is Movie seededFilm)
        {
            configure?.Invoke(seededFilm);
        }

        if (movie is Episode episode)
        {
            // A real episode is never a library's direct child: it sits under its series, which
            // takes the folder the caller named.
            var series = episodeSeries;
            if (series is null)
            {
                series = new Series
                {
                    Id = Guid.NewGuid(),
                    Name = name + " series",
                    Path = Path.Combine(Path.GetDirectoryName(mediaPath)!, "series-" + Guid.NewGuid().ToString("N")),
                    ParentId = parentId,
                    DateCreated = DateTime.UtcNow,
                    DateModified = DateTime.UtcNow,
                };
                series.PresentationUniqueKey = series.CreatePresentationUniqueKey();
                writes.CreateItems([series], null, CancellationToken.None);
            }

            episode.ParentId = series.Id;
            episode.SeriesId = series.Id;
            episode.SeriesName = series.Name;
            episode.SeriesPresentationUniqueKey = series.PresentationUniqueKey;
            episode.ParentIndexNumber = seasonNumber;
            episode.IndexNumber = episodeNumber;
        }

        Video Fill(Video video)
        {
            video.Id = Guid.NewGuid();
            video.Name = name;
            video.Path = mediaPath;
            video.Container = container;
            video.Size = new FileInfo(mediaPath).Length;
            video.RunTimeTicks = runTimeTicks;
            video.VideoType = VideoType.VideoFile;
            video.IsInMixedFolder = true;
            video.DateCreated = DateTime.UtcNow;
            video.DateModified = DateTime.UtcNow;
            video.Tags = tags ?? [];
            video.ParentId = parentId;
            return video;
        }

        // What a scan's refresh would have set: without it every seeded item shares one (empty) key,
        // and a query that groups versions by that key answers with one of them for all.
        movie.PresentationUniqueKey = movie.CreatePresentationUniqueKey();

        // No parent: this is the historical CreateItems path, not IItemStore - real IItemRepository/
        // IItemPersistenceService underneath (LibraryManagerItemStoreTests cross-checks the same call
        // against the real, non-mocked types this factory's DI container hands out).
        writes.CreateItems([movie], null, CancellationToken.None);

        // MediaSourceManager.GetStaticMediaSources reads MediaStreams from this repository, keyed by
        // item id (Tesserafin.Controller.Entities.BaseItem.GetVersionInfo) - never from the in-memory
        // item instance. Must be saved AFTER CreateItems: MediaStreamInfo declares a required
        // navigation to the owning BaseItemEntity row, which only exists once CreateItems has
        // persisted it.
        mediaStreamRepository.SaveMediaStreams(movie.Id, streams, CancellationToken.None);

        return movie.Id;
    }

    /// <summary>
    /// Makes a seeded video a version of another one, with what a merge saves.
    /// </summary>
    /// <param name="library">The library of the server.</param>
    /// <param name="writes">The item writes of the server.</param>
    /// <param name="videoId">The video that gets the version.</param>
    /// <param name="versionId">The video that becomes a version of it.</param>
    /// <returns>A task.</returns>
    public static async Task AddVersionAsync(ILibraryManager library, IItemWriteCommands writes, Guid videoId, Guid versionId)
    {
        ArgumentNullException.ThrowIfNull(library);
        ArgumentNullException.ThrowIfNull(writes);

        var version = library.GetItemById<Video>(versionId)!;
        version.SetPrimaryVersionId(videoId);
        await writes.UpdateItemAsync(version, null, ItemUpdateType.MetadataEdit, CancellationToken.None);

        var video = library.GetItemById<Video>(videoId)!;
        video.LinkedAlternateVersions = [new LinkedChild { ItemId = versionId, Type = LinkedChildType.LinkedAlternateVersion }];
        await writes.UpdateItemAsync(video, null, ItemUpdateType.MetadataEdit, CancellationToken.None);
    }

    /// <summary>
    /// Creates, persists, and registers a single-source <see cref="Audio"/> track for
    /// <paramref name="mediaPath"/>, the same way <see cref="SeedVideo"/> registers a video.
    /// </summary>
    /// <param name="writes">The real, DI-resolved item write commands.</param>
    /// <param name="mediaStreamRepository">The real, DI-resolved media stream repository.</param>
    /// <param name="mediaPath">The real file on disk to register.</param>
    /// <param name="container">The container of <paramref name="mediaPath"/> (for example <c>"mp3"</c>).</param>
    /// <param name="streams">The real, known media streams describing <paramref name="mediaPath"/>.</param>
    /// <param name="name">The track's display name.</param>
    /// <param name="runTimeTicks">The duration of <paramref name="mediaPath"/>.</param>
    /// <param name="audioBook">Whether to seed an <see cref="AudioBook"/> rather than a music track.</param>
    /// <returns>The new item's id.</returns>
    public static Guid SeedAudio(
        IItemWriteCommands writes,
        IMediaStreamRepository mediaStreamRepository,
        string mediaPath,
        string container,
        IReadOnlyList<MediaStream> streams,
        string name,
        long runTimeTicks,
        bool audioBook = false)
    {
        ArgumentNullException.ThrowIfNull(writes);
        ArgumentNullException.ThrowIfNull(mediaStreamRepository);
        ArgumentNullException.ThrowIfNull(streams);

        var track = audioBook ? new AudioBook() : new Audio();
        track.Id = Guid.NewGuid();
        track.Name = name;
        track.Path = mediaPath;
        track.Container = container;
        track.Size = new FileInfo(mediaPath).Length;
        track.RunTimeTicks = runTimeTicks;
        track.DateCreated = DateTime.UtcNow;
        track.DateModified = DateTime.UtcNow;
        track.PresentationUniqueKey = track.CreatePresentationUniqueKey();
        writes.CreateItems([track], null, CancellationToken.None);
        mediaStreamRepository.SaveMediaStreams(track.Id, streams, CancellationToken.None);
        return track.Id;
    }
}
