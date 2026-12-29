using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Entities.Audio;
using Tesserafin.Model.Entities;
using Tesserafin.Model.MetadataProviders;
using Tesserafin.Providers.Plugins.MusicBrainz;
using Tesserafin.Providers.Tests.Plugins;
using Xunit;

namespace Tesserafin.Providers.Tests.ExternalId
{
    public sealed class MusicBrainzExternalUrlProviderTests
    {
        private readonly TestProviderSettings _settings = new();

        [Fact]
        public void GetExternalUrls_MusicAlbumWithMusicBrainzAlbumId_ReturnsCorrectUrl()
        {
            var album = new MusicAlbum();
            album.SetProviderId(MetadataProvider.MusicBrainzAlbum, "a1b2c3d4-e5f6-7890-abcd-ef1234567890");

            var urls = new MusicBrainzAlbumExternalUrlProvider(_settings).GetExternalUrls(album);

            Assert.Contains(MusicBrainzSettings.DefaultServer + "/release/a1b2c3d4-e5f6-7890-abcd-ef1234567890", urls);
        }

        [Fact]
        public void GetExternalUrls_MusicAlbumWithNoMusicBrainzAlbumId_ReturnsNoUrl()
        {
            var album = new MusicAlbum();

            var urls = new MusicBrainzAlbumExternalUrlProvider(_settings).GetExternalUrls(album);

            Assert.Empty(urls);
        }

        [Fact]
        public void GetExternalUrls_NonAlbumWithMusicBrainzAlbumId_ReturnsNoUrl()
        {
            var artist = new MusicArtist();
            artist.SetProviderId(MetadataProvider.MusicBrainzAlbum, "a1b2c3d4-e5f6-7890-abcd-ef1234567890");

            var urls = new MusicBrainzAlbumExternalUrlProvider(_settings).GetExternalUrls(artist);

            Assert.Empty(urls);
        }

        [Fact]
        public void GetExternalUrls_MusicAlbumWithMusicBrainzAlbumArtistId_ReturnsCorrectUrl()
        {
            var album = new MusicAlbum();
            album.SetProviderId(MetadataProvider.MusicBrainzAlbumArtist, "a1b2c3d4-e5f6-7890-abcd-ef1234567890");

            var urls = new MusicBrainzAlbumArtistExternalUrlProvider(_settings).GetExternalUrls(album);

            Assert.Contains(MusicBrainzSettings.DefaultServer + "/artist/a1b2c3d4-e5f6-7890-abcd-ef1234567890", urls);
        }

        [Fact]
        public void GetExternalUrls_MusicAlbumWithNoMusicBrainzAlbumArtistId_ReturnsNoUrl()
        {
            var album = new MusicAlbum();

            var urls = new MusicBrainzAlbumArtistExternalUrlProvider(_settings).GetExternalUrls(album);

            Assert.Empty(urls);
        }

        [Fact]
        public void GetExternalUrls_MusicArtistWithMusicBrainzArtistId_ReturnsCorrectUrl()
        {
            var artist = new MusicArtist();
            artist.SetProviderId(MetadataProvider.MusicBrainzArtist, "a1b2c3d4-e5f6-7890-abcd-ef1234567890");

            var urls = new MusicBrainzArtistExternalUrlProvider(_settings).GetExternalUrls(artist);

            Assert.Contains(MusicBrainzSettings.DefaultServer + "/artist/a1b2c3d4-e5f6-7890-abcd-ef1234567890", urls);
        }

        [Fact]
        public void GetExternalUrls_PersonWithMusicBrainzArtistId_ReturnsCorrectUrl()
        {
            var person = new Person();
            person.SetProviderId(MetadataProvider.MusicBrainzArtist, "a1b2c3d4-e5f6-7890-abcd-ef1234567890");

            var urls = new MusicBrainzArtistExternalUrlProvider(_settings).GetExternalUrls(person);

            Assert.Contains(MusicBrainzSettings.DefaultServer + "/artist/a1b2c3d4-e5f6-7890-abcd-ef1234567890", urls);
        }

        [Fact]
        public void GetExternalUrls_MusicArtistWithNoMusicBrainzArtistId_ReturnsNoUrl()
        {
            var artist = new MusicArtist();

            var urls = new MusicBrainzArtistExternalUrlProvider(_settings).GetExternalUrls(artist);

            Assert.Empty(urls);
        }

        [Fact]
        public void GetExternalUrls_NonArtistWithMusicBrainzArtistId_ReturnsNoUrl()
        {
            var album = new MusicAlbum();
            album.SetProviderId(MetadataProvider.MusicBrainzArtist, "a1b2c3d4-e5f6-7890-abcd-ef1234567890");

            var urls = new MusicBrainzArtistExternalUrlProvider(_settings).GetExternalUrls(album);

            Assert.Empty(urls);
        }

        [Fact]
        public void GetExternalUrls_MusicAlbumWithMusicBrainzReleaseGroupId_ReturnsCorrectUrl()
        {
            var album = new MusicAlbum();
            album.SetProviderId(MetadataProvider.MusicBrainzReleaseGroup, "a1b2c3d4-e5f6-7890-abcd-ef1234567890");

            var urls = new MusicBrainzReleaseGroupExternalUrlProvider(_settings).GetExternalUrls(album);

            Assert.Contains(MusicBrainzSettings.DefaultServer + "/release-group/a1b2c3d4-e5f6-7890-abcd-ef1234567890", urls);
        }

        [Fact]
        public void GetExternalUrls_MusicAlbumWithNoMusicBrainzReleaseGroupId_ReturnsNoUrl()
        {
            var album = new MusicAlbum();

            var urls = new MusicBrainzReleaseGroupExternalUrlProvider(_settings).GetExternalUrls(album);

            Assert.Empty(urls);
        }

        [Fact]
        public void GetExternalUrls_AudioWithMusicBrainzTrackId_ReturnsCorrectUrl()
        {
            var audio = new Audio();
            audio.SetProviderId(MetadataProvider.MusicBrainzTrack, "a1b2c3d4-e5f6-7890-abcd-ef1234567890");

            var urls = new MusicBrainzTrackExternalUrlProvider(_settings).GetExternalUrls(audio);

            Assert.Contains(MusicBrainzSettings.DefaultServer + "/track/a1b2c3d4-e5f6-7890-abcd-ef1234567890", urls);
        }

        [Fact]
        public void GetExternalUrls_AudioWithNoMusicBrainzTrackId_ReturnsNoUrl()
        {
            var audio = new Audio();

            var urls = new MusicBrainzTrackExternalUrlProvider(_settings).GetExternalUrls(audio);

            Assert.Empty(urls);
        }

        [Fact]
        public void GetExternalUrls_NonAudioWithMusicBrainzTrackId_ReturnsNoUrl()
        {
            var album = new MusicAlbum();
            album.SetProviderId(MetadataProvider.MusicBrainzTrack, "a1b2c3d4-e5f6-7890-abcd-ef1234567890");

            var urls = new MusicBrainzTrackExternalUrlProvider(_settings).GetExternalUrls(album);

            Assert.Empty(urls);
        }
    }
}
