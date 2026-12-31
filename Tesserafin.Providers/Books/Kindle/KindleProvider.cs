using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Providers;
using Tesserafin.Data.Enums;
using Tesserafin.Model.Entities;

namespace Tesserafin.Providers.Books.Kindle;

/// <summary>
/// The title, the authors and the cover that a Kindle book holds.
/// </summary>
public partial class KindleProvider : ILocalMetadataProvider<Book>, IDynamicImageProvider
{
    private static readonly string[] _extensions = [".azw", ".azw3", ".mobi"];

    /// <inheritdoc />
    public string Name => "Kindle Metadata";

    /// <inheritdoc />
    public Task<MetadataResult<Book>> GetMetadata(ItemInfo info, IDirectoryService directoryService, CancellationToken cancellationToken)
        => Task.FromResult(Read(info.Path, ReadMetadata) ?? new MetadataResult<Book> { HasMetadata = false });

    /// <inheritdoc />
    public bool Supports(BaseItem item) => item is Book;

    /// <inheritdoc />
    public IEnumerable<ImageType> GetSupportedImages(BaseItem item) => [ImageType.Primary];

    /// <inheritdoc />
    public Task<DynamicImageResponse> GetImage(BaseItem item, ImageType type, CancellationToken cancellationToken)
    {
        var cover = Read(item.Path, file => file.GetCover());
        return Task.FromResult(cover is { } found
            ? new DynamicImageResponse { HasImage = true, Stream = new MemoryStream(found.Picture), Format = found.Format }
            : new DynamicImageResponse { HasImage = false });
    }

    /// <summary>What Amazon numbers its books with. Other programs write a number of their own there.</summary>
    [GeneratedRegex(@"^B[0-9A-Z]{9}\z")]
    private static partial Regex AmazonNumber();

    private static T? Read<T>(string path, Func<KindleFile, T?> read)
    {
        if (!_extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
        {
            return default;
        }

        using var stream = File.OpenRead(path);
        return KindleFile.Open(stream) is { } file ? read(file) : default;
    }

    private static MetadataResult<Book> ReadMetadata(KindleFile file)
    {
        var book = new Book { Name = file.GetTitle() ?? string.Empty };
        var result = new MetadataResult<Book> { Item = book, HasMetadata = true };

        foreach (var author in Values(file, 100))
        {
            result.AddPerson(new PersonInfo { Name = author, Type = PersonKind.Author });
        }

        foreach (var publisher in file.GetTexts(101).Take(1))
        {
            book.AddStudio(publisher);
        }

        foreach (var subject in Values(file, 105))
        {
            book.AddGenre(subject);
        }

        if (file.GetTexts(103).FirstOrDefault() is { } description)
        {
            book.Overview = BookText.FromHtml(description);
        }

        if (file.GetTexts(104).FirstOrDefault() is { } isbn)
        {
            book.SetProviderId("ISBN", isbn);
        }

        if (file.GetTexts(113).FirstOrDefault(number => AmazonNumber().IsMatch(number)) is { } amazon)
        {
            book.SetProviderId("Amazon", amazon);
        }

        // The day that the book states, wherever that was.
        if (DateTimeOffset.TryParse(file.GetTexts(106).FirstOrDefault(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date))
        {
            book.PremiereDate = DateTime.SpecifyKind(date.Date, DateTimeKind.Utc);
            book.ProductionYear = date.Year;
        }

        result.ResultLanguage = file.GetTexts(524).FirstOrDefault();
        return result;
    }

    /// <summary>A field written once for each value, or once for all of them.</summary>
    private static IEnumerable<string> Values(KindleFile file, uint type)
        => file.GetTexts(type)
            .SelectMany(text => text.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Distinct();
}
