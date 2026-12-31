using System.Linq;
using Moq;
using Tesserafin.Controller;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Library;
using Tesserafin.Data.Enums;
using Tesserafin.Model.IO;
using Tesserafin.Server.Core.Library.Resolvers.Books;
using Xunit;

namespace Tesserafin.Server.Implementations.Tests.Library;

public class BookResolverTests
{
    [Theory]
    [InlineData("Low Tide.epub")]
    [InlineData("Low Tide.mobi")]
    [InlineData("Low Tide.AZW3")]
    [InlineData("Low Tide.fb2")]
    [InlineData("Low Tide.fbz")]
    [InlineData("Low Tide.fb2.zip")]
    [InlineData("Low Tide.cbz")]
    [InlineData("Low Tide.pdf")]
    public void File_OfAKnownFormat_IsABook(string name)
        => Assert.Equal("Low Tide", Resolve("/books/" + name)?.Name);

    [Theory]
    [InlineData("Low Tide.zip")]
    [InlineData("Low Tide.txt")]
    [InlineData("Low Tide")]
    public void OtherFile_IsNone(string name)
        => Assert.Null(Resolve("/books/" + name));

    [Fact]
    public void Folder_WithOneBook_IsThatBook()
    {
        var book = Resolve("/books/Low Tide (2019)", "cover.jpg", "tide.fb2.zip");

        Assert.Equal(("Low Tide", 2019, "/books/Low Tide (2019)/tide.fb2.zip"), (book!.Name, book.ProductionYear, book.Path));
        Assert.Null(Resolve("/books/Shelf", "one.fb2", "two.epub"));
    }

    [Fact]
    public void Series_IsTheFolder_UnlessItIsTheLibrary()
    {
        Assert.Equal("Tides", Resolve(new Folder(), "/books/Tides/Low Tide.epub")!.SeriesName);
        Assert.Empty(Resolve(new LibraryFolder(), "/books/Low Tide.epub")!.SeriesName);
    }

    private static Book? Resolve(string path, params string[] files)
        => Resolve(new Folder(), path, files);

    private static Book? Resolve(Folder parent, string path, params string[] files)
        => new BookResolver().Resolve(new ItemResolveArgs(Mock.Of<IServerApplicationPaths>(), null)
        {
            Parent = parent,
            CollectionType = CollectionType.books,
            FileInfo = new FileSystemMetadata { FullName = path, IsDirectory = files.Length > 0 },
            FileSystemChildren = [.. files.Select(file => new FileSystemMetadata { FullName = path + "/" + file })]
        });

    private sealed class LibraryFolder : Folder
    {
        public override bool IsTopParent => true;
    }
}
