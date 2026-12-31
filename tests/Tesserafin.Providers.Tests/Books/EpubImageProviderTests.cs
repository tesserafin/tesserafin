using System;
using System.IO;
using System.IO.Compression;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Providers;
using Tesserafin.Model.Drawing;
using Tesserafin.Model.Entities;
using Tesserafin.Providers.Books.OpenPackagingFormat;
using Xunit;

namespace Tesserafin.Providers.Tests.Books;

/// <summary>
/// The ways an EPUB names its cover.
/// </summary>
public sealed class EpubImageProviderTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("tesserafin-epub-");

    public void Dispose() => _folder.Delete(true);

    [Theory]
    [InlineData("OEBPS/book.opf", "OEBPS/cover.jpg", "", "<item id='a' href='cover.jpg' media-type='image/jpeg' properties='cover-image'/>")]
    [InlineData("OEBPS/book.opf", "OEBPS/cover.jpg", "", "<item id='a' href='cover.jpg' media-type='image/jpeg' properties='svg cover-image'/>")]
    [InlineData("OEBPS/book.opf", "OEBPS/art/1.jpg", "<meta name='cover' content='a'/>", "<item id='b' href='2.jpg' media-type='image/jpeg'/><item id='a' href='art/1.jpg' media-type='image/jpeg'/>")]
    [InlineData("OEBPS/book.opf", "OEBPS/Images/c.jpg", "<meta name='cover' content='c.jpg'/>", "<item id='a' href='Images/c.jpg' media-type='image/jpeg'/>")]
    [InlineData("OEBPS/book.opf", "OEBPS/Images/My Art.jpg", "<meta name='cover' content='my art.jpg'/>", "<item id='a' href='Images/My%20Art.jpg' media-type='image/jpeg'/>")]
    [InlineData("OEBPS/book.opf", "OEBPS/c.jpg", "<meta name='cover' content=\"it's\"/>", "<item id='cover-image' href='c.jpg' media-type='image/jpeg'/>")]
    [InlineData("OEBPS/text/book.opf", "OEBPS/my art/c.jpg", "", "<item id='cover' href='../my%20art/c.jpg' media-type='image/jpeg'/>")]
    [InlineData("book.opf", "c.jpg", "", "<item id='cover' href='c.jpg' media-type='image/jpeg'/>")]
    [InlineData("OEBPS/book.opf", "OEBPS/c.jpg", "", "<item id='cover' href='/OEBPS/c.jpg' media-type='image/jpeg'/>")]
    [InlineData("book.opf", "c.jpg", "<meta name='cover' content=''/>", "<item href='other.jpg' media-type='image/jpeg'/><item id='cover' href='c.jpg' media-type='image/jpeg'/>")]
    public async Task Cover_IsFound(string opf, string cover, string metadata, string manifest)
    {
        var response = await ReadAsync(opf, cover, metadata, manifest);

        Assert.Equal((true, ImageFormat.Jpg), (response.HasImage, response.Format));
        Assert.Equal(7, response.Stream.ReadByte());
    }

    [Theory]
    [InlineData("<item id='cover' href='cover.xhtml' media-type='application/xhtml+xml'/>")]
    [InlineData("<item id='a' href='cover.jpg' media-type='image/jpeg'/>")]
    [InlineData("<item id='cover' href='gone.jpg' media-type='image/jpeg'/>")]
    public async Task Book_WithoutACover_HasNone(string manifest)
        => Assert.False((await ReadAsync("OEBPS/book.opf", "OEBPS/cover.jpg", string.Empty, manifest)).HasImage);

    private Task<DynamicImageResponse> ReadAsync(string opf, string cover, string metadata, string manifest)
        => new EpubImageProvider(NullLogger<EpubImageProvider>.Instance)
            .GetImage(new Book { Path = Make(opf, cover, metadata, manifest) }, ImageType.Primary, TestContext.Current.CancellationToken);

    private string Make(string opf, string cover, string metadata, string manifest)
    {
        var file = Path.Combine(_folder.FullName, "book.epub");
        using var archive = ZipFile.Open(file, ZipArchiveMode.Create);
        Write(archive, "META-INF/container.xml", $"<container xmlns='urn:oasis:names:tc:opendocument:xmlns:container'><rootfiles><rootfile full-path='{opf}'/></rootfiles></container>");
        Write(archive, opf, $"<package xmlns='http://www.idpf.org/2007/opf'><metadata>{metadata}</metadata><manifest>{manifest}</manifest></package>");
        Write(archive, cover, "\a");
        return file;
    }

    private static void Write(ZipArchive archive, string name, string content)
    {
        using var writer = new StreamWriter(archive.CreateEntry(name).Open());
        writer.Write(content);
    }
}
