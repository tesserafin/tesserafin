using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Moq;
using Tesserafin.Common.Configuration;
using Tesserafin.Controller.Library;
using Tesserafin.Controller.MediaEncoding;
using Tesserafin.Controller.Providers;
using Tesserafin.Controller.Setup;
using Tesserafin.Model.Entities;
using Tesserafin.Model.MetadataProviders;
using Tesserafin.Server.Core.Setup;
using Xunit;

namespace Tesserafin.Server.Implementations.Tests.Setup
{
    public sealed class SetupCheckTests : IDisposable
    {
        private readonly string _root = Directory.CreateTempSubdirectory("setup-check-").FullName;
        private readonly Mock<ILibraryStructureReader> _libraries = new();
        private readonly Mock<IMediaEncoder> _encoder = new();
        private readonly Mock<IApplicationPaths> _paths = new();

        public SetupCheckTests()
        {
            _libraries.Setup(i => i.GetVirtualFolders()).Returns([]);
            _paths.SetupGet(i => i.BackupPath).Returns(Path.Combine(_root, "backups"));
        }

        public void Dispose()
            => Directory.Delete(_root, true);

        [Fact]
        public async Task EachFolder_HasItsState()
        {
            var films = Directory.CreateDirectory(Path.Combine(_root, "films")).FullName;
            await File.WriteAllTextAsync(Path.Combine(films, "film.mkv"), "x", TestContext.Current.CancellationToken);
            var empty = Directory.CreateDirectory(Path.Combine(_root, "empty")).FullName;
            var missing = Path.Combine(_root, "missing");
            _libraries.Setup(i => i.GetVirtualFolders()).Returns(
            [
                new VirtualFolderInfo { Name = "Films", Locations = [films, empty] },
                new VirtualFolderInfo { Name = "Series", Locations = [missing] }
            ]);

            var report = await RunAsync();

            Assert.Equal(
                [
                    new LibraryFolderReport("Films", films, LibraryFolderState.Readable),
                    new LibraryFolderReport("Films", empty, LibraryFolderState.Empty),
                    new LibraryFolderReport("Series", missing, LibraryFolderState.Missing)
                ],
                report.Folders);
        }

        [Fact]
        public async Task AFolderTheServerMayNotRead_IsUnreadable()
        {
            if (OperatingSystem.IsWindows() || Environment.IsPrivilegedProcess)
            {
                Assert.Skip("Everything can be read.");
                return;
            }

            var closed = Directory.CreateDirectory(Path.Combine(_root, "closed"), UnixFileMode.None).FullName;
            _libraries.Setup(i => i.GetVirtualFolders()).Returns([new VirtualFolderInfo { Name = "Films", Locations = [closed] }]);

            var report = await RunAsync();
            Directory.Delete(closed);

            Assert.Equal(LibraryFolderState.Unreadable, Assert.Single(report.Folders).State);
        }

        [Fact]
        public async Task TheStoredKey_IsTheOneChecked()
        {
            var report = await RunAsync("stored-key", ProviderKeyState.Refused);

            Assert.Equal(ProviderKeyState.Refused, report.Posters);
        }

        [Fact]
        public async Task TheHardwareInUse_IsNamed_WithTheOnesThatFailed()
        {
            _encoder.SetupGet(i => i.HardwareSelection).Returns(new HardwareSelectionDecision(
                HardwareSelectionMode.Hardware,
                HardwareAccelerationType.vaapi,
                HardwareSelectionReason.AutoSelectedBackendVerified,
                HardwareAccelerationType.none,
                [HardwareAccelerationType.qsv, HardwareAccelerationType.vaapi],
                [
                    new HardwareProbeAttempt(HardwareAccelerationType.qsv, HardwareProbeOutcome.Timeout()),
                    new HardwareProbeAttempt(HardwareAccelerationType.vaapi, HardwareProbeOutcome.Timeout()),
                    new HardwareProbeAttempt(HardwareAccelerationType.vaapi, HardwareProbeOutcome.Success)
                ]));

            var report = (await RunAsync()).VideoConversion;

            Assert.Equal(HardwareAccelerationType.vaapi, report.Backend);
            Assert.Equal(HardwareSelectionReason.AutoSelectedBackendVerified, report.Reason);
            Assert.Equal([HardwareAccelerationType.qsv], report.Failed);
        }

        [Fact]
        public async Task WithoutFFmpeg_NoReasonIsGiven()
        {
            var report = (await RunAsync()).VideoConversion;

            Assert.Equal(HardwareAccelerationType.none, report.Backend);
            Assert.Null(report.Reason);
        }

        [Fact]
        public async Task TheBackupFolder_IsMade_AndNothingStaysInIt()
        {
            var report = (await RunAsync()).Backups;

            Assert.NotEqual(BackupFolderState.NotWritable, report.State);
            Assert.Empty(Directory.EnumerateFileSystemEntries(report.Path));
        }

        [Fact]
        public async Task ABackupFolderThatCannotBeMade_IsNotWritable()
        {
            var file = Path.Combine(_root, "file");
            await File.WriteAllTextAsync(file, "x", TestContext.Current.CancellationToken);
            _paths.SetupGet(i => i.BackupPath).Returns(Path.Combine(file, "backups"));

            Assert.Equal(BackupFolderState.NotWritable, (await RunAsync()).Backups.State);
        }

        private Task<SetupReport> RunAsync(string key = "", ProviderKeyState state = ProviderKeyState.Missing)
        {
            var settings = new Mock<IMetadataProviderSettings>();
            settings.SetupGet(i => i.Current).Returns(new MetadataProviderSettings { Tmdb = new TmdbSettings { ApiKey = key } });
            var tmdb = new Mock<ITmdbKeyCheck>(MockBehavior.Strict);
            tmdb.Setup(i => i.CheckAsync(key, It.IsAny<CancellationToken>())).ReturnsAsync(state);

            return new SetupCheck(_libraries.Object, settings.Object, tmdb.Object, _encoder.Object, _paths.Object).RunAsync(TestContext.Current.CancellationToken);
        }
    }
}
