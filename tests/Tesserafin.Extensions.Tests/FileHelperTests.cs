using System;
using System.IO;
using Xunit;

namespace Tesserafin.Extensions.Tests;

public sealed class FileHelperTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("tesserafin-files-").FullName;

    public void Dispose() => Directory.Delete(_root, true);

    [Fact]
    public void CreateEmpty_Valid_Correct()
    {
        var path = Path.Join(_root, "empty");

        FileHelper.CreateEmpty(path);

        Assert.Equal(0, new FileInfo(path).Length);
    }

    [Fact]
    public void WriteAtomically_CreatesOrReplaces_AndLeavesNothingElse()
    {
        var path = Path.Join(_root, "state");

        FileHelper.WriteAtomically(path, "a longer first version"u8);
        FileHelper.WriteAtomically(path, "second"u8);

        Assert.Equal("second", File.ReadAllText(path));
        Assert.Equal([path], Directory.GetFileSystemEntries(_root));
    }

    [Fact]
    public void WriteAtomically_ReplacesTheFile_ForReadersOfThePreviousOneToo()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows refuses to replace a file that is open without delete sharing.");
        var path = Path.Join(_root, "state");
        File.WriteAllText(path, "previous");
        using var reader = File.OpenText(path);

        FileHelper.WriteAtomically(path, "next"u8);

        // Written in place, the reader would find the new contents or a part of them.
        Assert.Equal("previous", reader.ReadToEnd());
        Assert.Equal("next", File.ReadAllText(path));
    }

    [Fact]
    public void WriteAtomically_WhenItFails_LeavesNothingBehind()
    {
        var path = Directory.CreateDirectory(Path.Join(_root, "taken")).FullName;

        Assert.ThrowsAny<Exception>(() => FileHelper.WriteAtomically(path, "contents"u8));

        Assert.Equal([path], Directory.GetFileSystemEntries(_root));
    }

    [Fact]
    public void WriteAtomically_ThroughALink_KeepsTheLink()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Creating a symbolic link needs a privilege on Windows.");
        var target = Path.Join(Directory.CreateDirectory(Path.Join(_root, "elsewhere")).FullName, "state");
        File.WriteAllText(target, "previous");
        var link = Path.Join(_root, "link");
        File.CreateSymbolicLink(link, target);

        FileHelper.WriteAtomically(link, "next"u8);

        Assert.Equal(target, new FileInfo(link).LinkTarget);
        Assert.Equal("next", File.ReadAllText(target));
    }

    [Fact]
    public void WriteAtomically_KeepsTheModeOfTheFile()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("Windows files have no Unix mode.");
            return;
        }

        const UnixFileMode Mode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.GroupWrite;
        var path = Path.Join(_root, "state");
        File.WriteAllText(path, "previous");
        File.SetUnixFileMode(path, Mode);

        FileHelper.WriteAtomically(path, "next"u8);

        Assert.Equal(Mode, File.GetUnixFileMode(path));
    }

    [Fact]
    public void KeepDamagedCopy_LeavesTheFileInPlace()
    {
        var path = Path.Join(_root, "state");
        File.WriteAllText(path, "damaged");

        var copy = FileHelper.KeepDamagedCopy(path);

        Assert.Equal(path + ".damaged", copy);
        Assert.Equal("damaged", File.ReadAllText(copy));
        Assert.Equal("damaged", File.ReadAllText(path));
    }
}
