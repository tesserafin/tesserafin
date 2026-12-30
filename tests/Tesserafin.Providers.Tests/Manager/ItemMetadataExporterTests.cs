using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Entities.Movies;
using Tesserafin.Controller.Library;
using Tesserafin.Controller.Playlists;
using Tesserafin.Model.Configuration;
using Tesserafin.Providers.Manager;
using Xunit;

namespace Tesserafin.Providers.Tests.Manager;

public sealed class ItemMetadataExporterTests
{
    [Fact]
    public async Task SelectedNames_IgnoreCase_AndNonFileExportsDoNotSuppressFilesystemEvents()
    {
        var item = new Folder { Name = "metadata", Path = "/media/movie.mkv" };
        var chosen = Saver("chosen");
        var other = Saver("other");
        var monitor = new Mock<ILibraryWriteTracker>(MockBehavior.Strict);
        var service = Service(monitor.Object);
        service.AddParts([chosen.Object, other.Object]);

        await service.SaveAsync(item, ItemUpdateType.MetadataEdit, TestContext.Current.CancellationToken, ["CHOSEN"]);

        chosen.Verify(s => s.SaveAsync(item, TestContext.Current.CancellationToken), Times.Once);
        other.Verify(s => s.SaveAsync(It.IsAny<BaseItem>(), It.IsAny<CancellationToken>()), Times.Never);
        monitor.VerifyNoOtherCalls();
        Assert.NotEqual(default, item.DateLastSaved);
    }

    [Fact]
    public async Task FailedFileExport_CompletesMonitoring_AndContinuesWithTheNextSaver()
    {
        var calls = new List<string>();
        var monitor = new Mock<ILibraryWriteTracker>();
        monitor.Setup(m => m.Begin("/media/item.nfo")).Callback(() => calls.Add("begin"));
        monitor.Setup(m => m.CompleteAsync("/media/item.nfo")).Callback(() => calls.Add("complete")).Returns(Task.CompletedTask);
        var file = new Mock<IMetadataFileSaver>();
        file.SetupGet(s => s.Name).Returns("file");
        file.Setup(s => s.IsEnabledFor(It.IsAny<BaseItem>(), It.IsAny<ItemUpdateType>())).Returns(true);
        file.Setup(s => s.GetSavePath(It.IsAny<BaseItem>())).Returns("/media/item.nfo");
        file.Setup(s => s.SaveAsync(It.IsAny<BaseItem>(), It.IsAny<CancellationToken>())).Callback(() => calls.Add("file")).ThrowsAsync(new IOException("sidecar is locked"));
        var next = Saver("next");
        next.Setup(s => s.SaveAsync(It.IsAny<BaseItem>(), It.IsAny<CancellationToken>())).Callback(() => calls.Add("next")).Returns(Task.CompletedTask);
        var service = Service(monitor.Object);
        service.AddParts([file.Object, next.Object]);

        await service.SaveAsync(new Folder { Name = "metadata" }, ItemUpdateType.MetadataEdit, TestContext.Current.CancellationToken);

        Assert.Equal(new[] { "begin", "file", "complete", "next" }, calls);
    }

    [Fact]
    public async Task Cancellation_StopsTheBatch_AndCompletesFileMonitoring()
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var monitor = new Mock<ILibraryWriteTracker>();
        var file = new Mock<IMetadataFileSaver>();
        file.SetupGet(s => s.Name).Returns("file");
        file.Setup(s => s.IsEnabledFor(It.IsAny<BaseItem>(), It.IsAny<ItemUpdateType>())).Returns(true);
        file.Setup(s => s.GetSavePath(It.IsAny<BaseItem>())).Returns("/media/item.nfo");
        file.Setup(s => s.SaveAsync(It.IsAny<BaseItem>(), It.IsAny<CancellationToken>())).Returns(async (BaseItem _, CancellationToken token) =>
        {
            await cancellation.CancelAsync();
            token.ThrowIfCancellationRequested();
        });
        monitor.Setup(m => m.CompleteAsync(It.IsAny<string>())).Returns(Task.CompletedTask);
        var next = Saver("next");
        var service = Service(monitor.Object);
        service.AddParts([file.Object, next.Object]);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.SaveAsync(new Folder { Name = "metadata" }, ItemUpdateType.MetadataEdit, cancellation.Token));

        monitor.Verify(m => m.CompleteAsync("/media/item.nfo"), Times.Once);
        next.Verify(s => s.SaveAsync(It.IsAny<BaseItem>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData(typeof(Movie), true, ItemUpdateType.MetadataImport, false, true)]
    [InlineData(typeof(Movie), false, ItemUpdateType.MetadataImport, true, false)]
    [InlineData(typeof(Movie), false, ItemUpdateType.MetadataEdit, false, false)]
    [InlineData(typeof(Movie), false, ItemUpdateType.MetadataEdit, true, true)]
    [InlineData(typeof(BoxSet), false, ItemUpdateType.MetadataImport, false, true)]
    [InlineData(typeof(Playlist), false, ItemUpdateType.MetadataImport, false, true)]
    public void GetSavers_FollowsTheLibrary_AndKeepsAnExistingFileUpToDate(Type itemType, bool saveNfo, ItemUpdateType reason, bool fileExists, bool expected)
    {
        var item = (BaseItem)Activator.CreateInstance(itemType)!;
        var saver = new Mock<IMetadataFileSaver>();
        saver.Setup(s => s.IsEnabledFor(item, reason)).Returns(true);
        saver.Setup(s => s.GetSavePath(item)).Returns(fileExists ? typeof(ItemMetadataExporterTests).Assembly.Location : "/nowhere/item.nfo");
        var service = Service(Mock.Of<ILibraryWriteTracker>(), saveNfo);
        service.AddParts([saver.Object]);

        Assert.Equal(expected, service.GetSavers(item, new LibraryOptions { SaveNfo = saveNfo }, reason, false).Any());
    }

    private static ItemMetadataExporter Service(ILibraryWriteTracker monitor, bool saveNfo = true)
    {
        var options = new Mock<ILibraryItemOptions>();
        options.Setup(o => o.GetLibraryOptions(It.IsAny<BaseItem>())).Returns(new LibraryOptions { SaveNfo = saveNfo });
        return new ItemMetadataExporter(options.Object, monitor, NullLogger<ItemMetadataExporter>.Instance);
    }

    private static Mock<IMetadataSaver> Saver(string name)
    {
        var saver = new Mock<IMetadataSaver>();
        saver.SetupGet(s => s.Name).Returns(name);
        saver.Setup(s => s.IsEnabledFor(It.IsAny<BaseItem>(), It.IsAny<ItemUpdateType>())).Returns(true);
        saver.Setup(s => s.SaveAsync(It.IsAny<BaseItem>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        return saver;
    }
}
