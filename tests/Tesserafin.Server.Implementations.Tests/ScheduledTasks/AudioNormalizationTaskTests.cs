using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Tesserafin.Common.Configuration;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Entities.Audio;
using Tesserafin.Controller.Library;
using Tesserafin.Controller.MediaEncoding;
using Tesserafin.Controller.Persistence;
using Tesserafin.Data.Enums;
using Tesserafin.Model.Configuration;
using Tesserafin.Model.Globalization;
using Tesserafin.Server.Core.ScheduledTasks.Tasks;
using Xunit;

namespace Tesserafin.Server.Implementations.Tests.ScheduledTasks;

public sealed class AudioNormalizationTaskTests : IDisposable
{
    private readonly string _encoder = Path.Combine(Path.GetTempPath(), "encoder-" + Guid.NewGuid().ToString("N"));

    public void Dispose() => File.Delete(_encoder);

    // It was measured again at each run, as only two tracks or more were saved.
    [Fact]
    public async Task TrackAlone_IsSaved()
    {
        await WriteEncoder("    I:         -14.2 LUFS");
        var track = new Audio { Id = Guid.NewGuid(), Path = "/music/track.flac" };
        var library = new Folder();
        var root = new Mock<AggregateFolder>();
        root.Setup(r => r.Children).Returns([library]);
        var items = new Mock<ILibraryManager>();
        items.Setup(l => l.RootFolder).Returns(root.Object);
        items.Setup(l => l.GetLibraryOptions(library)).Returns(new LibraryOptions { EnableLUFSScan = true });
        items.Setup(l => l.GetItemList(It.IsAny<InternalItemsQuery>()))
            .Returns((InternalItemsQuery query) => query.IncludeItemTypes.Contains(BaseItemKind.Audio) ? [track] : []);
        var persistence = new Mock<IItemPersistenceService>();
        var task = new AudioNormalizationTask(
            persistence.Object,
            items.Object,
            Mock.Of<IMediaEncoder>(encoder => encoder.EncoderPath == _encoder),
            Mock.Of<IApplicationPaths>(),
            Mock.Of<ILocalizationManager>(),
            NullLogger<AudioNormalizationTask>.Instance);

        await task.ExecuteAsync(new Progress<double>(), TestContext.Current.CancellationToken);

        Assert.Equal(-14.2f, track.LUFS);
        persistence.Verify(p => p.SaveItems(It.Is<IReadOnlyList<BaseItem>>(saved => saved.Single() == track), It.IsAny<CancellationToken>()), Times.Once);
    }

    // A shell writes the file. If this process did, a test that starts a program at that moment could keep it
    // open, and it could not be run.
    private async Task WriteEncoder(string output)
    {
        using var shell = Process.Start("/bin/sh", ["-c", $"printf '#!/bin/sh\\necho \"{output}\" >&2\\n' > '{_encoder}' && chmod +x '{_encoder}'"]);
        await shell.WaitForExitAsync(TestContext.Current.CancellationToken);
    }
}
