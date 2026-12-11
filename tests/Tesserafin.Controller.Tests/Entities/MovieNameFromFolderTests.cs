using Tesserafin.Controller.Entities.Movies;
using Tesserafin.Model.Entities;
using Xunit;

namespace Tesserafin.Controller.Tests.Entities;

public class MovieNameFromFolderTests
{
    [Theory]
    [InlineData("/m/Film 14/Octopussy (1983).mkv", "Octopussy (1983)")]
    [InlineData("/m/The Shack (2017)/The.Shack.2017.MULTi.mkv", "The Shack (2017)")]
    [InlineData("/m/La Haine/lahaine.mkv", "La Haine")]
    [InlineData("/m/Film 1/Movie.1080p.mkv", "Film 1")]
    [InlineData("/m/Blade Runner 2049/br2049.1080p.mkv", "Blade Runner 2049")]
    [InlineData("/m/Yao.mkv/Yao.mkv", "Yao")]
    public void GetNameFromOwnFolder_VideoFile_PrefersTheNameWithTheYear(string path, string expected)
        => Assert.Equal(expected, Movie.GetNameFromOwnFolder(new Movie { Path = path, VideoType = VideoType.VideoFile }));

    [Fact]
    public void GetNameFromOwnFolder_Dvd_UsesTheFolder()
        => Assert.Equal("Film 14", Movie.GetNameFromOwnFolder(new Movie { Path = "/m/Film 14", VideoType = VideoType.Dvd }));
}
