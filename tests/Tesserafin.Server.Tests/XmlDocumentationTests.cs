using System;
using System.IO;
using System.Linq;
using Tesserafin.Server.Filters;
using Xunit;

namespace Tesserafin.Server.Tests;

public sealed class XmlDocumentationTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("tesserafin-xmldoc-");

    public void Dispose() => _directory.Delete(recursive: true);

    [Theory]
    [InlineData("Tesserafin.Api.xml", "Tesserafin.Model.xml", "Tesserafin.common.xml")]
    [InlineData("Tesserafin.common.xml", "Tesserafin.Api.xml", "Tesserafin.Model.xml")]
    [InlineData("Tesserafin.Model.xml", "Tesserafin.common.xml", "Tesserafin.Api.xml")]
    public void InOrder_FilesInAnyOrder_SortsThemOrdinally(params string[] files)
        => Assert.Equal(["Tesserafin.Api.xml", "Tesserafin.Model.xml", "Tesserafin.common.xml"], XmlDocumentation.InOrder(files));

    [Fact]
    public void Files_ReadsOnlyTheXmlFilesOfTheDirectoryItself()
    {
        Write("Tesserafin.common.xml", "<doc />");
        Write("Tesserafin.Model.xml", "<doc />");
        Write("Tesserafin.Api.xml", "<doc />");
        Write("Tesserafin.Server.dll", string.Empty);
        _directory.CreateSubdirectory("nested");
        Write(Path.Combine("nested", "Tesserafin.Nested.xml"), "<doc />");

        var files = XmlDocumentation.Files(_directory.FullName).Select(Path.GetFileName);

        Assert.Equal(["Tesserafin.Api.xml", "Tesserafin.Model.xml", "Tesserafin.common.xml"], files);
    }

    [Theory]
    [InlineData("<see cref=\"T:Tesserafin.Model.Dto.BaseItemDto\" />", "<c>BaseItemDto</c>")]
    [InlineData("<seealso cref=\"T:Tesserafin.Model.Dto.BaseItemDto\" />", "<c>BaseItemDto</c>")]
    [InlineData("<see cref=\"P:Tesserafin.Model.Dto.BaseItemDto.Name\" />", "<c>BaseItemDto.Name</c>")]
    [InlineData("<see cref=\"F:Tesserafin.Playback.Decision.StreamingProtocol.Hls\" />", "<c>StreamingProtocol.Hls</c>")]
    [InlineData("<see cref=\"M:Tesserafin.Api.Controllers.UserController.GetUser(System.Guid,System.Int32)\" />", "<c>UserController.GetUser</c>")]
    [InlineData("<see cref=\"T:Tesserafin.Model.Dto.BaseItemDto\">the <c>item</c></see>", "the <c>item</c>")]
    [InlineData("<see cref=\"T:Tesserafin.A\" /> <see cref=\"T:Tesserafin.B\" />", "<c>A</c> <c>B</c>")]
    [InlineData("<see langword=\"null\" />", "<see langword=\"null\" />")]
    public void Read_NamesWhatACommentRefersToWithoutItsNamespace(string written, string expected)
    {
        var file = Write(
            "Tesserafin.Api.xml",
            $"<doc><members><member name=\"T:Tesserafin.Api.Thing\"><summary>Uses {written} here.</summary></member></members></doc>");

        var summary = XmlDocumentation.Read(file).CreateNavigator().SelectSingleNode("//member[@name='T:Tesserafin.Api.Thing']/summary");

        Assert.Equal($"Uses {expected} here.", summary?.InnerXml);
    }

    private string Write(string name, string content)
    {
        var path = Path.Combine(_directory.FullName, name);
        File.WriteAllText(path, content);
        return path;
    }
}
