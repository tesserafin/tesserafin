using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Moq;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Providers;
using Tesserafin.Data.Enums;
using Tesserafin.Model.Drawing;
using Tesserafin.Model.Entities;
using Tesserafin.Providers.Books.Kindle;
using Xunit;

namespace Tesserafin.Providers.Tests.Books;

/// <summary>
/// One book in the three layouts of the Kindle, made with calibre 8.5 from an EPUB.
/// </summary>
public sealed class KindleProviderTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("tesserafin-kindle-");
    private readonly KindleProvider _provider = new();

    public void Dispose() => _folder.Delete(true);

    [Theory]
    [InlineData("tide.mobi")]
    [InlineData("tide.azw3")]
    [InlineData("tide-both.mobi")]
    public async Task Book_HasWhatItsFileSays(string file)
    {
        var result = await ReadAsync(TestFile(file));

        Assert.True(result.HasMetadata);
        var book = result.Item;
        Assert.Equal("Low Tide, a Première", book.Name);
        Assert.Equal(["Inès Carrow", "Tomas Vale"], result.People.Select(person => person.Name));
        Assert.All(result.People, person => Assert.Equal(PersonKind.Author, person.Type));
        Assert.Equal(["Breakwater Press"], book.Studios);
        Assert.Equal(["Mystery", "Sea"], book.Genres);
        Assert.Equal("A lamp & a letter.\n\nNobody came.", book.Overview);
        Assert.Equal(2019, book.ProductionYear);
        Assert.Equal("9780000000002", book.GetProviderId("ISBN"));
        Assert.Null(book.GetProviderId("Amazon"));
        Assert.Equal("en", result.ResultLanguage);
    }

    [Fact]
    public async Task Book_IsOfTheDayItSays_WhereverThatWas()
    {
        var bytes = await File.ReadAllBytesAsync(TestFile("tide.mobi"), TestContext.Current.CancellationToken);
        var place = bytes.AsSpan().IndexOf("2019-04-02T00:00:00+00:00"u8);
        "2019-01-01T00:00:00+13:00"u8.CopyTo(bytes.AsSpan(place));
        var file = Path.Combine(_folder.FullName, "island.mobi");
        await File.WriteAllBytesAsync(file, bytes, TestContext.Current.CancellationToken);

        var book = (await ReadAsync(file)).Item;

        Assert.Equal((2019, new DateTime(2019, 1, 1, 0, 0, 0, DateTimeKind.Utc)), (book.ProductionYear, book.PremiereDate));
    }

    [Theory]
    [InlineData("tide.mobi")]
    [InlineData("tide.azw3")]
    [InlineData("tide-both.mobi")]
    public async Task Book_HasItsCover(string file)
    {
        var cover = await _provider.GetImage(new Book { Path = TestFile(file) }, ImageType.Primary, TestContext.Current.CancellationToken);

        Assert.True(cover.HasImage);
        Assert.Equal(ImageFormat.Jpg, cover.Format);
        var start = new byte[3];
        cover.Stream.ReadExactly(start);
        Assert.Equal([0xFF, 0xD8, 0xFF], start);
    }

    [Fact]
    public async Task OtherFile_IsLeftToTheOthers()
    {
        var file = Path.Combine(_folder.FullName, "novel.epub");
        await File.WriteAllTextAsync(file, "PK", TestContext.Current.CancellationToken);

        Assert.False((await ReadAsync(file)).HasMetadata);
    }

    /// <summary>Whatever is cut or overwritten, the answer is a book, no book, or no cover: never a failure.</summary>
    /// <param name="file">The whole book.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Theory]
    [InlineData("tide.mobi")]
    [InlineData("tide.azw3")]
    public async Task DamagedFile_IsReadWithoutFailing(string file)
    {
        var whole = await File.ReadAllBytesAsync(TestFile(file), TestContext.Current.CancellationToken);
        var damaged = Path.Combine(_folder.FullName, "damaged.mobi");
        var random = new Random(1);
        for (var turn = 0; turn < 400; turn++)
        {
            var bytes = whole.ToArray();
            if (turn % 2 == 0)
            {
                bytes = bytes[..random.Next(bytes.Length)];
            }
            else
            {
                // In the lists at the start, where every length and place is
                random.NextBytes(bytes.AsSpan(random.Next(78, 2000), random.Next(1, 9)));
            }

            await File.WriteAllBytesAsync(damaged, bytes, TestContext.Current.CancellationToken);

            await ReadAsync(damaged);
            await _provider.GetImage(new Book { Path = damaged }, ImageType.Primary, TestContext.Current.CancellationToken);
        }
    }

    private static string TestFile(string name) => Path.Combine("Test Data", "Books", name);

    private Task<MetadataResult<Book>> ReadAsync(string path)
        => _provider.GetMetadata(new ItemInfo(new Book { Path = path }), Mock.Of<IDirectoryService>(), TestContext.Current.CancellationToken);
}
