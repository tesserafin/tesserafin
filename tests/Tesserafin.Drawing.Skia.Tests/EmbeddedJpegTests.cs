using System.Linq;
using SkiaSharp;
using Xunit;

namespace Tesserafin.Drawing.Skia.Tests;

/// <summary>
/// Looks for the picture to show in what could be the file of a camera.
/// </summary>
public sealed class EmbeddedJpegTests
{
    /// <summary>
    /// The largest picture is found, and nothing of the file after it.
    /// </summary>
    [Fact]
    public void FindLargest_AmongThumbnailsAndSensorData_IsThePictureAlone()
    {
        var small = Jpeg(32, 16);
        var large = Jpeg(320, 160);
        var medium = Jpeg(64, 32);
        byte[] sensor = [0xFF, 0xD8, 0xFF, 0xC3, 0, 11, 14, 0x10, 0, 0x18, 0, 1, 1, 0x11, 0, 0xFF, 0xDA, 0, 8, 1, 1, 0, 1, 0, 0, 0x55, 0xFF, 0xD9];
        var rest = Enumerable.Repeat((byte)0x55, 5000);
        byte[] file = [0x49, 0x49, 0x2A, 0, .. small, .. sensor, .. large, .. rest, .. medium, .. rest];

        var found = EmbeddedJpeg.FindLargest(file);

        Assert.NotNull(found);
        Assert.Equal(large, file[found.Value]);
    }

    /// <summary>
    /// Nothing of the file after it, be it one byte.
    /// </summary>
    /// <param name="after">How many bytes there are after the picture.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void FindLargest_NearTheEndOfTheFile_StopsAtTheEndOfThePicture(int after)
    {
        var picture = Jpeg(32, 16);
        byte[] file = [.. picture, .. new byte[after]];

        Assert.Equal(picture.Length, EmbeddedJpeg.FindLargest(file)!.Value.End.Value);
    }

    /// <summary>
    /// The end of a file that was not copied whole is no reason to show nothing.
    /// </summary>
    [Fact]
    public void FindLargest_InAFileCutShort_IsWhatIsLeft()
    {
        var file = Jpeg(320, 160)[..^40];

        var found = EmbeddedJpeg.FindLargest(file);

        Assert.NotNull(found);
        Assert.Equal(file, file[found.Value]);
    }

    /// <summary>
    /// The data of a sensor is not a picture.
    /// </summary>
    [Fact]
    public void FindLargest_WithoutAPicture_IsNothing()
        => Assert.Null(EmbeddedJpeg.FindLargest([0x49, 0x49, 0x2A, 0, 0xFF, 0xD8, 0xFF, 0xC3, 0, 11, 14, 0x10, 0, 0x18, 0, 1, 1, 0x11, 0, 0xFF, 0xD8, 0xFF]));

    private static byte[] Jpeg(int width, int height)
    {
        using var picture = new SKBitmap(width, height);
        for (var x = 0; x < width; x++)
        {
            for (var y = 0; y < height; y++)
            {
                picture.SetPixel(x, y, new SKColor((byte)(x * 7), (byte)(y * 13), (byte)(x * y)));
            }
        }

        using var data = picture.Encode(SKEncodedImageFormat.Jpeg, 95);
        return data.ToArray();
    }
}
