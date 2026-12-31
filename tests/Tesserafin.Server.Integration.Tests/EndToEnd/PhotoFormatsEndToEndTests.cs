using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;
using Tesserafin.Api.Models.LibraryStructureDto;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Library;
using Tesserafin.Controller.Persistence;
using Tesserafin.Extensions.Json;
using Tesserafin.Model.Configuration;
using Tesserafin.Model.Dto;
using Xunit;

namespace Tesserafin.Server.Integration.Tests.EndToEnd;

/// <summary>
/// Puts a photo of each kind in a library, and looks at what a browser is given for it: a picture that
/// it can draw, the right way up, in its own colours.
/// </summary>
public sealed class PhotoFormatsEndToEndTests(E2eApplicationFactory factory) : IClassFixture<E2eApplicationFactory>
{
    private static readonly SKColor[] _asWritten = [new(200, 40, 40), new(40, 200, 40), new(40, 40, 200), new(200, 200, 40)];

    // The same numbers in Display P3, on a screen that has the colours of sRGB.
    private static readonly SKColor[] _fromDisplayP3 = [new(218, 0, 26), new(0, 204, 0), new(40, 40, 208), new(200, 200, 0)];

    private static readonly string _photos = Path.Combine(AppContext.BaseDirectory, "Test Data", "photos");

    [Fact(Timeout = 180_000)]
    public async Task EveryKindOfPhoto_IsShownUprightInItsColours()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = factory.CreateClient();
        var (token, userId) = await factory.EnsureAuthenticatedAsync();
        client.DefaultRequestHeaders.AddAuthHeader(token);

        var directory = Directory.CreateTempSubdirectory("photo-formats-").FullName;
        try
        {
            var files = Directory.GetFiles(_photos).Where(file => !file.EndsWith(".md", StringComparison.Ordinal)).Order(StringComparer.Ordinal).ToList();
            foreach (var file in files)
            {
                File.Copy(file, Path.Combine(directory, Path.GetFileName(file)));
            }

            var body = new AddVirtualFolderDto { LibraryOptions = new LibraryOptions { PathInfos = [new MediaPathInfo(directory)], UseOnlineSources = false } };
            using var added = await client.PostAsJsonAsync("Library/VirtualFolders?collectionType=homevideos&refreshLibrary=false&name=PhotoFormats", body, JsonDefaults.Options, cancellationToken);
            Assert.Equal(HttpStatusCode.NoContent, added.StatusCode);
            await factory.Services.GetRequiredService<ILibraryScanCoordinator>().ScanAsync(new Progress<double>(), cancellationToken);

            var catalogue = factory.Services.GetRequiredService<IItemRepository>();
            var wrong = new List<string>();
            foreach (var name in files.Select(file => Path.GetFileName(file)!))
            {
                if (catalogue.GetItemList(new InternalItemsQuery { Path = Path.Combine(directory, name) }) is not [Photo photo])
                {
                    wrong.Add($"{name}: not in the library");
                    continue;
                }

                var isOnItsSide = name is "telephone.heic" or "wide.jpg" or "camera.nef" or "web.avif";
                var dto = await client.GetFromJsonAsync<BaseItemDto>($"Items/{photo.Id}?userId={userId}", JsonDefaults.Options, cancellationToken);
                if (name is not "scan.jp2" && Math.Abs((dto!.PrimaryImageAspectRatio ?? 0) - (isOnItsSide ? 0.5 : 2)) > 0.01)
                {
                    wrong.Add($"{name}: the ratio is {dto.PrimaryImageAspectRatio}");
                }

                // As it is, then small, as in a grid.
                foreach (var query in new[] { string.Empty, "?maxWidth=64&maxHeight=64&format=Jpg" })
                {
                    using var response = await client.GetAsync($"Items/{photo.Id}/Images/Primary{query}", cancellationToken);
                    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                    var type = response.Content.Headers.ContentType?.MediaType;
                    using var codec = SKCodec.Create(new MemoryStream(await response.Content.ReadAsByteArrayAsync(cancellationToken)));
                    using var picture = codec is null ? null : SKBitmap.Decode(codec);
                    var problem = type is not ("image/jpeg" or "image/png" or "image/webp" or "image/bmp" or "image/gif" or "image/x-icon")
                        ? $"a browser does not draw {type}"
                        : Compare(picture, name is "telephone.heic" or "wide.jpg" ? _fromDisplayP3 : _asWritten, isOnItsSide);
                    if (problem is not null)
                    {
                        wrong.Add($"{name}{query}: {problem}");
                    }
                }
            }

            Assert.True(wrong.Count == 0, string.Join('\n', wrong));

            var camera = Assert.IsType<Photo>(Assert.Single(catalogue.GetItemList(new InternalItemsQuery { Path = Path.Combine(directory, "camera.nef") })));
            Assert.Equal(("Test", "Camera", new DateTime(2020, 2, 29, 12, 34, 56)), (camera.CameraMake, camera.CameraModel, camera.PremiereDate!.Value.ToLocalTime()));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static string? Compare(SKBitmap? picture, SKColor[] colours, bool isOnItsSide)
    {
        if (picture is null)
        {
            return "this is not a picture";
        }

        if ((picture.Height > picture.Width) != isOnItsSide)
        {
            return $"{picture.Width} by {picture.Height}";
        }

        // Turned to the right, the lower left corner comes first.
        SKColor[] expected = isOnItsSide ? [colours[2], colours[0], colours[3], colours[1]] : colours;
        for (var corner = 0; corner < 4; corner++)
        {
            var (row, column) = Math.DivRem(corner, 2);
            var seen = picture.GetPixel(picture.Width * (1 + (column * 2)) / 4, picture.Height * (1 + (row * 2)) / 4);
            if (Math.Abs(seen.Red - expected[corner].Red) > 12 || Math.Abs(seen.Green - expected[corner].Green) > 12 || Math.Abs(seen.Blue - expected[corner].Blue) > 12)
            {
                return $"{seen} and not {expected[corner]} in the corner {corner}";
            }
        }

        return null;
    }
}
