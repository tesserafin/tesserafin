using System;
using System.IO;
using System.Linq;
using System.Net.Http.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Tesserafin.Api.Models.LibraryStructureDto;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Entities.Audio;
using Tesserafin.Controller.Entities.Movies;
using Tesserafin.Controller.Library;
using Tesserafin.Controller.Providers;
using Tesserafin.Data.Enums;
using Tesserafin.Model.Configuration;
using Tesserafin.Model.IO;
using Xunit;

namespace Tesserafin.Server.Integration.Tests;

/// <summary>
/// An artist or a person is in no library: their name goes online only if a library that holds their media uses
/// the online sources.
/// </summary>
public sealed class OnlineSourcesEndToEndTests(TesserafinApplicationFactory factory) : IClassFixture<TesserafinApplicationFactory>
{
    [Fact]
    public async Task NamesOfArtistsAndPeople_GoOnline_OnlyIfALibraryOfTheirMediaDoes()
    {
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.AddAuthHeader(await AuthHelper.CompleteStartupAsync(client));
        var cancellationToken = TestContext.Current.CancellationToken;
        var services = factory.Services;
        var source = Directory.CreateTempSubdirectory("online-sources-").FullName;
        try
        {
            foreach (var name in new[] { "open", "closed" })
            {
                // An empty folder could be a disk that is not there: the scan leaves it out.
                var folder = Directory.CreateDirectory(Path.Combine(source, name)).FullName;
                await File.WriteAllTextAsync(Path.Combine(folder, "note.txt"), string.Empty, cancellationToken);
                var body = new AddVirtualFolderDto
                {
                    LibraryOptions = new LibraryOptions
                    {
                        PathInfos = [new MediaPathInfo(folder)],
                        UseOnlineSources = false
                    }
                };
                using var created = await client.PostAsJsonAsync($"Library/VirtualFolders?name={name}", body, cancellationToken);
                created.EnsureSuccessStatusCode();
            }

            await services.GetRequiredService<ILibraryScanCoordinator>().ScanAsync(new Progress<double>(), cancellationToken).WaitAsync(TimeSpan.FromSeconds(60), cancellationToken);
            await AddMediaAsync("open", "Alice");
            await AddMediaAsync("closed", "Bob");

            Assert.Empty(Sources("Alice"));

            var store = services.GetRequiredService<ILibraryOptionsStore>();
            var options = store.Get(Library("open").Path);
            options.UseOnlineSources = true;
            store.Save(Library("open").Path, options);

            Assert.Equal(["TheMovieDb", "TheMovieDb", "MusicBrainz", "TheAudioDB", "TheAudioDB"], Sources("Alice"));
            Assert.Empty(Sources("Bob"));
        }
        finally
        {
            Directory.Delete(source, true);
        }

        CollectionFolder Library(string name)
        {
            var id = services.GetRequiredService<ILibraryStructureReader>().GetVirtualFolders().Single(folder => folder.Name == name).ItemId;
            return (CollectionFolder)services.GetRequiredService<IItemLookupService>().GetItemById(Guid.Parse(id!))!;
        }

        async Task AddMediaAsync(string library, string name)
        {
            var folder = services.GetRequiredService<IItemLookupService>().GetItemById(Library(library).PhysicalFolderIds.Single())!;
            var film = new Movie { Id = Guid.NewGuid(), Name = $"Film with {name}", Path = Path.Combine(folder.Path, "film.mkv") };
            var song = new Audio { Id = Guid.NewGuid(), Name = $"Song of {name}", Path = Path.Combine(folder.Path, "song.flac"), Artists = [name] };
            film.SetParent((Folder)folder);
            song.SetParent((Folder)folder);
            services.GetRequiredService<IItemWriteCommands>().CreateItems([film, song], folder, cancellationToken);
            await services.GetRequiredService<IItemPeopleCommands>().UpdateAsync(film, [new PersonInfo { Name = name, Type = PersonKind.Actor }], cancellationToken);
        }

        string[] Sources(string name)
        {
            var providers = services.GetRequiredService<IProviderManager>();
            var person = services.GetRequiredService<IItemPeopleService>().GetPerson(name)!;
            var artist = services.GetRequiredService<IItemWriteCommands>().GetOrCreateNamedItem<MusicArtist>(name, cancellationToken);
            return
            [
                .. providers.GetMetadataProviders<Person>(person).OfType<IRemoteMetadataProvider>().Select(provider => provider.Name),
                .. RemoteImages(person),
                .. providers.GetMetadataProviders<MusicArtist>(artist).OfType<IRemoteMetadataProvider>().Select(provider => provider.Name),
                .. RemoteImages(artist)
            ];

            string[] RemoteImages(BaseItem item)
                => [.. providers.GetImageProviders(item, new ImageRefreshOptions(new DirectoryService(services.GetRequiredService<IFileSystem>()))).OfType<IRemoteImageProvider>().Select(provider => provider.Name)];
        }
    }
}
