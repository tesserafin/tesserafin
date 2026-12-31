using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Xml;
using Moq;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Providers;
using Tesserafin.Data.Enums;
using Tesserafin.Model.Drawing;
using Tesserafin.Model.Entities;
using Tesserafin.Providers.Books.FictionBook;
using Xunit;

namespace Tesserafin.Providers.Tests.Books;

public sealed class FictionBookProviderTests : IDisposable
{
    private const string Text = """
        <?xml version="1.0" encoding="windows-1251"?>
        <FictionBook xmlns="http://www.gribuser.ru/xml/fictionbook/2.0" xmlns:l="http://www.w3.org/1999/xlink">
          <description>
            <title-info>
              <genre>sf_space</genre><genre>sf_history</genre><genre>det_classic</genre><genre>city_fantasy</genre>
              <author><first-name>Инес</first-name><middle-name>П.</middle-name><last-name>Карроу</last-name></author>
              <author><nickname>tide</nickname></author>
              <book-title>Низкая
                вода</book-title>
              <annotation><p>A lamp &amp; a <strong>letter</strong>.</p><p>Nobody came.</p></annotation>
              <date value="2019-04-02">April 2019</date>
              <coverpage><image l:href="#cover.png"/></coverpage>
              <lang>ru</lang>
              <translator><first-name>Tomas</first-name><last-name>Vale</last-name></translator>
              <sequence name="Маяк" number="2"/>
            </title-info>
            <document-info><author><nickname>scanner</nickname></author><date>2021</date></document-info>
            <publish-info><publisher>Breakwater</publisher><year>2020</year><isbn>978-0-00-000000-2</isbn></publish-info>
          </description>
          <body><section><p>The lamp had not been lit.</p></section></body>
          <binary id="other.png" content-type="image/png">AAAA</binary>
          <binary id="cover.png" content-type="image/png">
            iVBORw0K
            GgoAAAA=
          </binary>
        </FictionBook>
        """;

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("tesserafin-fb2-");
    private readonly FictionBookProvider _provider = new();

    public FictionBookProviderTests()
    {
        // As the server does when it starts
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    public void Dispose() => _folder.Delete(true);

    [Theory]
    [InlineData("book.fb2")]
    [InlineData("BOOK.FB2")]
    [InlineData("book.fb2.zip")]
    [InlineData("book.fbz")]
    public async Task Book_HasWhatItsFileSays(string name)
    {
        var file = Write(name, Text);

        var result = await ReadAsync(file);

        Assert.True(result.HasMetadata);
        var book = result.Item;
        Assert.Equal("Низкая вода", book.Name);
        Assert.Equal(
            [("Инес П. Карроу", PersonKind.Author), ("tide", PersonKind.Author), ("Tomas Vale", PersonKind.Translator)],
            result.People.Select(person => (person.Name, person.Type)));
        Assert.Equal(["Science Fiction", "Mystery", "City fantasy"], book.Genres);
        Assert.Equal("A lamp & a letter.\n\nNobody came.", book.Overview);
        Assert.Equal(("Маяк", 2), (book.SeriesName, book.IndexNumber));
        Assert.Equal((2019, new DateTime(2019, 4, 2, 0, 0, 0, DateTimeKind.Utc)), (book.ProductionYear, book.PremiereDate));
        Assert.Equal(["Breakwater"], book.Studios);
        Assert.Equal("978-0-00-000000-2", book.GetProviderId("ISBN"));
        Assert.Equal("ru", result.ResultLanguage);

        var cover = await CoverAsync(file);
        Assert.Equal((true, ImageFormat.Png), (cover.HasImage, cover.Format));
        using var picture = new MemoryStream();
        await cover.Stream.CopyToAsync(picture, TestContext.Current.CancellationToken);
        Assert.Equal([0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0], picture.ToArray());
    }

    [Fact]
    public async Task Book_WithoutTheRest_HasItsTitleAndTheYearOfItsEdition()
    {
        var file = Write("book.fb2", "<FictionBook><description><title-info><book-title>Alone</book-title></title-info><publish-info><year>1987</year></publish-info></description><body/></FictionBook>");

        var result = await ReadAsync(file);

        Assert.Equal(("Alone", 1987), (result.Item.Name, result.Item.ProductionYear));
        Assert.Null(result.Item.Overview);
        Assert.False((await CoverAsync(file)).HasImage);
    }

    [Fact]
    public async Task Book_WrittenCarelessly_IsReadAllTheSame()
    {
        var file = Write("book.fb2", """
            <FictionBook><description><title-info>
              <book-title>Alone</book-title>
              <annotation>Nobody   came.</annotation>
              <date> 2001-05-01 </date>
              <coverpage><image href="#c"/></coverpage>
              <sequence/><sequence name="Lights" number="3"/>
            </title-info></description><body/>
            <binary id="c" content-type="picture">iVBORw0KGgoAAAA=</binary></FictionBook>
            """);

        var book = (await ReadAsync(file)).Item;

        Assert.Equal("Nobody came.", book.Overview);
        Assert.Equal((2001, new DateTime(2001, 5, 1, 0, 0, 0, DateTimeKind.Utc)), (book.ProductionYear, book.PremiereDate));
        Assert.Equal(("Lights", 3), (book.SeriesName, book.IndexNumber));
        Assert.True((await CoverAsync(file)).HasImage);
    }

    [Fact]
    public async Task Book_OfOneYear_KeepsIt()
    {
        var file = Write("book.fb2", "<FictionBook><description><title-info><book-title>Alone</book-title><date value=\"1998\">spring</date></title-info></description><body/></FictionBook>");

        Assert.Equal(1998, (await ReadAsync(file)).Item.ProductionYear);
    }

    [Theory]
    [InlineData("book.epub", Text)]
    [InlineData("book.fb2", "<html><body/></html>")]
    public async Task OtherFile_IsLeftToTheOthers(string name, string content)
    {
        var file = Write(name, content);

        Assert.False((await ReadAsync(file)).HasMetadata);
        Assert.False((await CoverAsync(file)).HasImage);
    }

    [Fact]
    public async Task Book_CannotReadAnotherFile()
    {
        var secret = Write("secret.txt", "secret");
        var file = Write("book.fb2", $"<!DOCTYPE FictionBook [<!ENTITY x SYSTEM \"file://{secret}\">]><FictionBook><description><title-info><book-title>&x;</book-title></title-info></description></FictionBook>");

        await Assert.ThrowsAsync<XmlException>(() => ReadAsync(file));
    }

    private string Write(string name, string content)
    {
        var file = Path.Combine(_folder.FullName, name);
        var bytes = Encoding.GetEncoding(1251).GetBytes(content);
        if (Path.GetExtension(name) is ".zip" or ".fbz")
        {
            using var archive = ZipFile.Open(file, ZipArchiveMode.Create);
            using var entry = archive.CreateEntry("book.fb2").Open();
            entry.Write(bytes);
        }
        else
        {
            File.WriteAllBytes(file, bytes);
        }

        return file;
    }

    private Task<MetadataResult<Book>> ReadAsync(string path)
        => _provider.GetMetadata(new ItemInfo(new Book { Path = path }), Mock.Of<IDirectoryService>(), TestContext.Current.CancellationToken);

    private Task<DynamicImageResponse> CoverAsync(string path)
        => _provider.GetImage(new Book { Path = path }, ImageType.Primary, TestContext.Current.CancellationToken);
}
