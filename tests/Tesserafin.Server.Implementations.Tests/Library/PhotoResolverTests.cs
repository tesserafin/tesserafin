using Tesserafin.Naming.Common;
using Tesserafin.Server.Core.Library.Resolvers;
using Xunit;

namespace Tesserafin.Server.Implementations.Tests.Library;

public class PhotoResolverTests
{
    [Theory]
    [InlineData("/photos/Holiday.mp4", "/photos/Holiday.jpg", true)]
    [InlineData("/photos/Holiday.mp4", "/photos/Holiday-poster.PNG", true)]
    [InlineData("/photos/Holiday.mp4", "/photos/Beach.jpg", false)]
    [InlineData("/photos/Holiday.txt", "/photos/Holiday.jpg", false)]
    // A telephone stores a photo and the seconds around it.
    [InlineData("/photos/IMG_0001.MOV", "/photos/IMG_0001.HEIC", false)]
    [InlineData("/photos/DSC_0001.MOV", "/photos/DSC_0001.NEF", false)]
    public void IsOwnedByMedia_ThePosterOfAVideo_AndNotAPhoto(string file, string image, bool isPoster)
        => Assert.Equal(isPoster, PhotoResolver.IsOwnedByMedia(new NamingOptions(), file, image));
}
