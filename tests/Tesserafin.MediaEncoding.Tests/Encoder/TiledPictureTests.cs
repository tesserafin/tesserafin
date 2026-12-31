using Tesserafin.MediaEncoding.Encoder;
using Xunit;

namespace Tesserafin.MediaEncoding.Tests.Encoder;

public class TiledPictureTests
{
    // Two tiles of 512 points beside each other for a picture of 1000 by 500, after another grid: that of
    // the depths, for example.
    private const string Telephone = """
        {
          "stream_groups": [
            {
              "type": "Tile Grid",
              "components": [{ "width": 100, "height": 50, "horizontal_offset": 0, "vertical_offset": 0, "subcomponents": [{ "stream_index": 0, "tile_horizontal_offset": 0, "tile_vertical_offset": 0 }] }],
              "disposition": { "default": 0 },
              "streams": [{ "index": 0 }]
            },
            {
              "type": "Tile Grid",
              "components": [{
                "width": 1000, "height": 500, "horizontal_offset": 0, "vertical_offset": 6,
                "subcomponents": [
                  { "stream_index": 0, "tile_horizontal_offset": 0, "tile_vertical_offset": 0 },
                  { "stream_index": 1, "tile_horizontal_offset": 512, "tile_vertical_offset": 0 }
                ]
              }],
              "disposition": { "default": 1 },
              "streams": [{ "index": 3 }, { "index": 4 }]
            }
          ]
        }
        """;

    [Fact]
    public void GetFilter_Tiles_ArePutInTheirPlacesAndCut()
        => Assert.Equal("[0:3][0:4]xstack=inputs=2:layout=0_0|512_0,crop=1000:500:0:6", TiledPicture.GetFilter(Telephone));

    [Theory]
    [InlineData("")]
    [InlineData("{ }")]
    [InlineData("""{ "stream_groups": [] }""")]
    [InlineData("""{ "stream_groups": [{ "type": "IAMF Audio Element" }] }""")]
    public void GetFilter_OnePiece_IsNothing(string probe)
        => Assert.Null(TiledPicture.GetFilter(probe));
}
