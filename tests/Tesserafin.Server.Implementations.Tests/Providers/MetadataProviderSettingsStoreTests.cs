using System;
using System.IO;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Tesserafin.Common.Configuration;
using Tesserafin.Model.MetadataProviders;
using Tesserafin.Providers.Manager;
using Tesserafin.Server.Core.Serialization;
using Xunit;

namespace Tesserafin.Server.Implementations.Tests.Providers
{
    public sealed class MetadataProviderSettingsStoreTests : IDisposable
    {
        private readonly string _root = Directory.CreateTempSubdirectory("tesserafin-providers-").FullName;

        private string SettingsFile => Path.Combine(_root, "config", "metadataproviders.xml");

        private string PreviousFolder => Path.Combine(_root, "plugins", "configurations");

        public void Dispose() => Directory.Delete(_root, true);

        [Fact]
        public void Current_NothingStored_HasTheDefaults()
        {
            var settings = CreateStore().Current;

            Assert.Empty(settings.Tmdb.ApiKey);
            Assert.Equal(15, settings.Tmdb.MaxCastMembers);
            Assert.Equal(MusicBrainzSettings.DefaultServer, settings.MusicBrainz.Server);
            Assert.False(File.Exists(SettingsFile));
        }

        [Fact]
        public void Save_IsReadBack_AndTellsTheListeners()
        {
            var store = CreateStore();
            var saved = 0;
            store.Saved += (_, _) => saved++;

            store.Save(new MetadataProviderSettings
            {
                Tmdb = new TmdbSettings { ApiKey = "tmdb", IncludeAdult = true },
                ListenBrainz = new ListenBrainzSettings { Algorithm = SimilarityAlgorithm.SessionBased75Days }
            });

            Assert.Equal(1, saved);
            Assert.Equal("tmdb", store.Current.Tmdb.ApiKey);
            var read = CreateStore().Current;
            Assert.Equal("tmdb", read.Tmdb.ApiKey);
            Assert.True(read.Tmdb.IncludeAdult);
            Assert.Equal(SimilarityAlgorithm.SessionBased75Days, read.ListenBrainz.Algorithm);
        }

        [Fact]
        public void Current_DamagedFile_IsKeptAside()
        {
            const string Damaged = "<MetadataProviderSettings><Tmdb><ApiKey>tm";
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsFile)!);
            File.WriteAllText(SettingsFile, Damaged);

            Assert.Empty(CreateStore().Current.Tmdb.ApiKey);
            Assert.Equal(Damaged, File.ReadAllText(SettingsFile + ".damaged"));
        }

        [Fact]
        public void Current_FilesOf030_AreTakenOverOnce()
        {
            Directory.CreateDirectory(PreviousFolder);
            WritePrevious("Tmdb", "<TmdbApiKey>tmdb</TmdbApiKey><ExcludeTagsMovies>true</ExcludeTagsMovies><MaxCastMembers>3</MaxCastMembers>");
            WritePrevious("Omdb", "<OmdbApiKey>omdb</OmdbApiKey>");
            WritePrevious("AudioDb", "<AudioDbApiKey>audio</AudioDbApiKey><ReplaceAlbumName>true</ReplaceAlbumName>");
            WritePrevious("MusicBrainz", "<Server>https://mb.example.org</Server><RateLimit>0.5</RateLimit>");
            WritePrevious("StudioImages", "<RepositoryUrl>https://img.example.org</RepositoryUrl>");
            File.WriteAllText(Path.Combine(PreviousFolder, "Tesserafin.Plugin.ListenBrainz.xml"), "<PluginConf");

            var settings = CreateStore().Current;

            Assert.Equal("tmdb", settings.Tmdb.ApiKey);
            Assert.True(settings.Tmdb.ExcludeTagsMovies);
            Assert.Equal(3, settings.Tmdb.MaxCastMembers);
            Assert.Equal("omdb", settings.Omdb.ApiKey);
            Assert.Equal("audio", settings.AudioDb.ApiKey);
            Assert.True(settings.AudioDb.ReplaceAlbumName);
            Assert.Equal("https://mb.example.org", settings.MusicBrainz.Server);
            Assert.Equal(0.5, settings.MusicBrainz.RateLimit);
            Assert.Equal("https://img.example.org", settings.StudioImages.RepositoryUrl);
            Assert.Equal(ListenBrainzSettings.DefaultLabsServer, settings.ListenBrainz.LabsServer);

            // The damaged one stays: nothing took it over.
            Assert.Equal("Tesserafin.Plugin.ListenBrainz.xml", Path.GetFileName(Assert.Single(Directory.GetFiles(PreviousFolder))));
            Assert.Equal("tmdb", CreateStore().Current.Tmdb.ApiKey);
        }

        [Fact]
        public void Current_FilesOf030_AreUsedAndKept_WhenTheNewFileCannotBeWritten()
        {
            Directory.CreateDirectory(PreviousFolder);
            WritePrevious("Tmdb", "<TmdbApiKey>tmdb</TmdbApiKey>");
            // A file where the folder has to be.
            File.WriteAllText(Path.Combine(_root, "config"), string.Empty);

            Assert.Equal("tmdb", CreateStore().Current.Tmdb.ApiKey);
            Assert.Single(Directory.GetFiles(PreviousFolder));
        }

        private void WritePrevious(string provider, string content)
            => File.WriteAllText(
                Path.Combine(PreviousFolder, $"Tesserafin.Plugin.{provider}.xml"),
                $"""<?xml version="1.0" encoding="utf-8"?><PluginConfiguration xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">{content}</PluginConfiguration>""");

        private MetadataProviderSettingsStore CreateStore()
            => new(
                Mock.Of<IApplicationPaths>(p => p.ProgramDataPath == _root && p.ConfigurationDirectoryPath == Path.Combine(_root, "config")),
                new MyXmlSerializer(),
                NullLogger<MetadataProviderSettingsStore>.Instance);
    }
}
