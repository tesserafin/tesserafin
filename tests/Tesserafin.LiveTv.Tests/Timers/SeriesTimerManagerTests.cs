using System;
using System.IO;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Tesserafin.Common.Configuration;
using Tesserafin.Controller.LiveTv;
using Tesserafin.LiveTv.Timers;
using Xunit;

namespace Tesserafin.LiveTv.Tests.Timers;

public sealed class SeriesTimerManagerTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("tesserafin-timers-").FullName;
    private readonly string _file;

    public SeriesTimerManagerTests()
    {
        _file = Path.Combine(Directory.CreateDirectory(Path.Combine(_root, "livetv")).FullName, "seriestimers.json");
    }

    public void Dispose() => Directory.Delete(_root, true);

    [Fact]
    public void SavedTimers_AreReadBack()
    {
        CreateManager().Add(new SeriesTimerInfo { Id = "one", Name = "News" });

        Assert.Equal("News", Assert.Single(CreateManager().GetAll()).Name);
        Assert.Equal([_file], Directory.GetFiles(Path.GetDirectoryName(_file)!));
    }

    [Fact]
    public void DamagedTimers_SurviveTheNextSave()
    {
        const string Damaged = "[{\"Id\":\"one\",\"Name\":\"Ne";
        File.WriteAllText(_file, Damaged);
        var manager = CreateManager();

        manager.Add(new SeriesTimerInfo { Id = "two" });

        Assert.Equal("two", Assert.Single(CreateManager().GetAll()).Id);
        Assert.Equal(Damaged, File.ReadAllText(_file + ".damaged"));
    }

    private SeriesTimerManager CreateManager()
        => new(
            NullLogger<SeriesTimerManager>.Instance,
            Mock.Of<IConfigurationManager>(c => c.CommonApplicationPaths == Mock.Of<IApplicationPaths>(p => p.DataPath == _root)));
}
