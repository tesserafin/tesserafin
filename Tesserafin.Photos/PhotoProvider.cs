using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MetadataExtractor;
using MetadataExtractor.Formats.Exif;
using MetadataExtractor.Formats.Heif;
using MetadataExtractor.Formats.Iptc;
using MetadataExtractor.Formats.Jpeg;
using MetadataExtractor.Formats.Xmp;
using Microsoft.Extensions.Logging;
using Tesserafin.Controller.Drawing;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Library;
using Tesserafin.Controller.Providers;
using Tesserafin.Model.Drawing;
using Tesserafin.Model.Entities;
using Tesserafin.Model.IO;
using Directory = MetadataExtractor.Directory;

namespace Tesserafin.Photos;

/// <summary>
/// Reads what a camera wrote in a photo: when, where and how it was taken, and which way up it is.
/// </summary>
public class PhotoProvider : ICustomMetadataProvider<Photo>, IForcedProvider, IHasItemChangeMonitor
{
    private readonly ILogger<PhotoProvider> _logger;
    private readonly IImageProcessor _imageProcessor;
    private readonly IFileSystem _fileSystem;

    /// <summary>
    /// Initializes a new instance of the <see cref="PhotoProvider" /> class.
    /// </summary>
    /// <param name="logger">The logger.</param>
    /// <param name="imageProcessor">The image processor.</param>
    /// <param name="fileSystem">The filesystem used for local image metadata.</param>
    public PhotoProvider(ILogger<PhotoProvider> logger, IImageProcessor imageProcessor, IFileSystem fileSystem)
    {
        _logger = logger;
        _imageProcessor = imageProcessor;
        _fileSystem = fileSystem;
    }

    /// <inheritdoc />
    public string Name => "Embedded Information";

    /// <inheritdoc />
    public bool HasChanged(BaseItem item, IDirectoryService directoryService)
    {
        if (item.IsFileProtocol)
        {
            var file = directoryService.GetFile(item.Path);
            return file is not null && item.HasChanged(file.LastWriteTimeUtc);
        }

        return false;
    }

    /// <inheritdoc />
    public Task<ItemUpdateType> FetchAsync(Photo item, MetadataRefreshOptions options, CancellationToken cancellationToken)
    {
        item.SetImagePath(ImageType.Primary, item.Path, _fileSystem);
        item.Width = 0;
        item.Height = 0;

        try
        {
            using var file = new FileStream(item.Path, FileMode.Open, FileAccess.Read, FileShare.Read);
            Describe(item, ImageMetadataReader.ReadMetadata(file));
        }
        catch (ImageProcessingException ex)
        {
            _logger.LogDebug(ex, "Nothing to read in the photo {Path}", item.Path);
        }
        catch (IOException ex)
        {
            _logger.LogError(ex, "Cannot read the photo {Path}", item.Path);
        }

        if (item.Width <= 0 || item.Height <= 0)
        {
            var size = _imageProcessor.GetImageDimensions(item.Path);
            item.Width = size.Width;
            item.Height = size.Height;
        }

        const ItemUpdateType Result = ItemUpdateType.ImageUpdate | ItemUpdateType.MetadataImport;
        return Task.FromResult(Result);
    }

    private static void Describe(Photo item, IReadOnlyList<Directory> directories)
    {
        var camera = directories.OfType<ExifIfd0Directory>().FirstOrDefault();
        var shot = directories.OfType<ExifSubIfdDirectory>().ToList();
        var heif = directories.OfType<HeicImagePropertiesDirectory>().FirstOrDefault();
        (item.Width, item.Height) = GetSize(directories);

        item.CameraMake = Text(camera, ExifDirectoryBase.TagMake);
        item.CameraModel = Text(camera, ExifDirectoryBase.TagModel);
        item.Software = Text(camera, ExifDirectoryBase.TagSoftware);
        item.Orientation = GetOrientation(camera, heif);

        item.ExposureTime = Number(shot, ExifDirectoryBase.TagExposureTime);
        item.ShutterSpeed = Number(shot, ExifDirectoryBase.TagShutterSpeed);
        item.Aperture = Number(shot, ExifDirectoryBase.TagFNumber);
        item.FocalLength = Number(shot, ExifDirectoryBase.TagFocalLength);
        item.IsoSpeedRating = (int?)Number(shot, ExifDirectoryBase.TagIsoEquivalent);

        DescribePlace(item, directories.OfType<GpsDirectory>().FirstOrDefault());

        if ((Taken(shot, ExifDirectoryBase.TagDateTimeOriginal)
            ?? Taken(shot, ExifDirectoryBase.TagDateTimeDigitized)
            ?? Taken([camera], ExifDirectoryBase.TagDateTime)) is { } taken)
        {
            item.DateCreated = taken.ToUniversalTime();
            item.PremiereDate = taken;
            item.ProductionYear = taken.Year;
        }

        DescribeWords(item, directories, Text(camera, ExifDirectoryBase.TagImageDescription));
    }

    /// <summary>
    /// The size that a file says its picture has. A RAW file also gives that of its thumbnails.
    /// </summary>
    private static (int Width, int Height) GetSize(IReadOnlyList<Directory> directories)
        => directories.Select(directory => directory switch
            {
                HeicImagePropertiesDirectory heif when heif.Name.Contains("Primary", StringComparison.Ordinal)
                    => Size(heif, HeicImagePropertiesDirectory.TagImageWidth, HeicImagePropertiesDirectory.TagImageHeight),
                ExifDirectoryBase => Size(directory, ExifDirectoryBase.TagImageWidth, ExifDirectoryBase.TagImageHeight),
                JpegDirectory => Size(directory, JpegDirectory.TagImageWidth, JpegDirectory.TagImageHeight),
                _ => default
            })
            .MaxBy(size => (long)size.Width * size.Height);

    private static (int Width, int Height) Size(Directory directory, int widthTag, int heightTag)
        => directory.TryGetInt32(widthTag, out var width) && directory.TryGetInt32(heightTag, out var height) ? (width, height) : default;

    private static void DescribePlace(Photo item, GpsDirectory? gps)
    {
        item.Latitude = null;
        item.Longitude = null;
        item.Altitude = null;
        if (gps is null)
        {
            return;
        }

        // Some telephones write zeros when they do not know.
        if (gps.TryGetGeoLocation(out var place) && !place.IsZero)
        {
            item.Latitude = place.Latitude;
            item.Longitude = place.Longitude;
        }

        if (gps.TryGetRational(GpsDirectory.TagAltitude, out var altitude) && altitude.Denominator != 0)
        {
            var belowSea = gps.TryGetByte(GpsDirectory.TagAltitudeRef, out var side) && side == 1;
            item.Altitude = belowSea ? -altitude.ToDouble() : altitude.ToDouble();
        }
    }

    private static void DescribeWords(Photo item, IReadOnlyList<Directory> directories, string? description)
    {
        var xmp = directories.OfType<XmpDirectory>().SelectMany(directory => directory.GetXmpProperties())
            .GroupBy(property => property.Key, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First().Value, StringComparer.Ordinal);
        var iptc = directories.OfType<IptcDirectory>().FirstOrDefault();

        var title = NullIfBlank(xmp.GetValueOrDefault("dc:title[1]")) ?? Text(iptc, IptcDirectory.TagObjectName);
        if (title is not null && !item.LockedFields.Contains(MetadataField.Name))
        {
            item.Name = title;
        }

        item.Overview = NullIfBlank(xmp.GetValueOrDefault("dc:description[1]")) ?? Text(iptc, IptcDirectory.TagCaption) ?? description;

        // One key for each word: dc:subject[1], dc:subject[2]...
        var words = xmp.Where(property => property.Key.StartsWith("dc:subject[", StringComparison.Ordinal)).Select(property => property.Value).ToList();
        item.Tags = [.. (words.Count > 0 ? words : iptc?.GetKeywords() ?? []).Where(word => !string.IsNullOrWhiteSpace(word)).Distinct(StringComparer.OrdinalIgnoreCase)];

        item.CommunityRating = float.TryParse(xmp.GetValueOrDefault("xmp:Rating"), CultureInfo.InvariantCulture, out var rating) && rating >= 0 ? rating : null;
    }

    private static ImageOrientation? GetOrientation(ExifIfd0Directory? camera, HeicImagePropertiesDirectory? heif)
    {
        // A HEIF file turns by its own property, whatever its Exif says, and against the clock.
        if (heif is not null)
        {
            return heif.TryGetInt32(HeicImagePropertiesDirectory.TagRotation, out var degrees)
                ? degrees switch
                {
                    90 => ImageOrientation.LeftBottom,
                    180 => ImageOrientation.BottomRight,
                    270 => ImageOrientation.RightTop,
                    _ => ImageOrientation.TopLeft
                }
                : ImageOrientation.TopLeft;
        }

        return camera is not null
            && camera.TryGetInt32(ExifDirectoryBase.TagOrientation, out var orientation)
            && Enum.IsDefined((ImageOrientation)orientation)
            ? (ImageOrientation)orientation
            : null;
    }

    private static DateTime? Taken(IEnumerable<Directory?> directories, int tag)
    {
        foreach (var directory in directories)
        {
            if (directory is not null && directory.TryGetDateTime(tag, out var taken) && taken.Year > 1)
            {
                return taken;
            }
        }

        return null;
    }

    private static double? Number(IEnumerable<Directory> directories, int tag)
    {
        foreach (var directory in directories)
        {
            if (directory.TryGetDouble(tag, out var number) && double.IsFinite(number))
            {
                return number;
            }
        }

        return null;
    }

    private static string? Text(Directory? directory, int tag)
        => NullIfBlank(directory?.GetString(tag));

    private static string? NullIfBlank(string? text)
        => string.IsNullOrWhiteSpace(text) ? null : text.Trim().Trim('\0');
}
