using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Providers;
using Tesserafin.Data.Enums;
using Tesserafin.Model.Entities;

namespace Tesserafin.Providers.Books.FictionBook;

/// <summary>
/// The title, the authors, the series and the cover that a FictionBook holds.
/// </summary>
public class FictionBookProvider : ILocalMetadataProvider<Book>, IDynamicImageProvider
{
    /// <summary>
    /// The families of the genres: the format has a fixed list of codes, like "sf_space" and "det_classic".
    /// </summary>
    private static readonly FrozenDictionary<string, string> _genres = new Dictionary<string, string>
    {
        ["adv"] = "Adventure",
        ["adventure"] = "Adventure",
        ["antique"] = "Classics",
        ["child"] = "Children",
        ["children"] = "Children",
        ["comp"] = "Computers",
        ["computers"] = "Computers",
        ["det"] = "Mystery",
        ["detective"] = "Mystery",
        ["dramaturgy"] = "Drama",
        ["home"] = "Home",
        ["humor"] = "Humor",
        ["love"] = "Romance",
        ["nonf"] = "Nonfiction",
        ["nonfiction"] = "Nonfiction",
        ["poetry"] = "Poetry",
        ["prose"] = "Fiction",
        ["ref"] = "Reference",
        ["reference"] = "Reference",
        ["religion"] = "Religion",
        ["sci"] = "Science",
        ["science"] = "Science",
        ["sf"] = "Science Fiction",
        ["thriller"] = "Thriller"
    }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    /// <inheritdoc />
    public string Name => "FictionBook Metadata";

    /// <inheritdoc />
    public Task<MetadataResult<Book>> GetMetadata(ItemInfo info, IDirectoryService directoryService, CancellationToken cancellationToken)
    {
        var description = FictionBookFile.Is(info.Path) ? FictionBookFile.ReadDescription(info.Path) : null;
        return Task.FromResult(description?.Child("title-info") is { } title
            ? ReadMetadata(title, description.Child("publish-info"))
            : new MetadataResult<Book> { HasMetadata = false });
    }

    /// <inheritdoc />
    public bool Supports(BaseItem item) => item is Book;

    /// <inheritdoc />
    public IEnumerable<ImageType> GetSupportedImages(BaseItem item) => [ImageType.Primary];

    /// <inheritdoc />
    public Task<DynamicImageResponse> GetImage(BaseItem item, ImageType type, CancellationToken cancellationToken)
    {
        var cover = FictionBookFile.Is(item.Path) ? FictionBookFile.ReadCover(item.Path) : null;
        return Task.FromResult(cover is { } found
            ? new DynamicImageResponse { HasImage = true, Stream = new MemoryStream(found.Picture), Format = found.Format }
            : new DynamicImageResponse { HasImage = false });
    }

    private static MetadataResult<Book> ReadMetadata(XElement title, XElement? published)
    {
        var book = new Book { Name = TextOf(title, "book-title") ?? string.Empty };
        var result = new MetadataResult<Book>
        {
            Item = book,
            HasMetadata = true,
            ResultLanguage = TextOf(title, "lang")
        };

        foreach (var element in title.Elements())
        {
            switch (element.Name.LocalName)
            {
                case "author" when NameOf(element) is { } author:
                    result.AddPerson(new PersonInfo { Name = author, Type = PersonKind.Author });
                    break;
                case "translator" when NameOf(element) is { } translator:
                    result.AddPerson(new PersonInfo { Name = translator, Type = PersonKind.Translator });
                    break;
                case "genre" when GenreOf(element.Value.Trim()) is { } genre:
                    book.AddGenre(genre);
                    break;
            }
        }

        if (title.Child("annotation") is { } annotation)
        {
            // Its paragraphs, or what is written there without any.
            book.Overview = annotation.HasElements
                ? string.Join("\n\n", annotation.Elements().Select(TextOf).OfType<string>())
                : TextOf(annotation);
        }

        var series = title.Elements().FirstOrDefault(element => element.Name.LocalName == "sequence" && !string.IsNullOrWhiteSpace((string?)element.Attribute("name")));
        if (series is not null)
        {
            book.SeriesName = ((string?)series.Attribute("name"))!.Trim();
            if (int.TryParse((string?)series.Attribute("number"), CultureInfo.InvariantCulture, out var number))
            {
                book.IndexNumber = number;
            }
        }

        if (published is not null)
        {
            if (TextOf(published, "publisher") is { } publisher)
            {
                book.AddStudio(publisher);
            }

            if (TextOf(published, "isbn") is { } isbn)
            {
                book.SetProviderId("ISBN", isbn);
            }
        }

        // When it was written, which can be a year alone, or else when it was printed.
        var written = title.Child("date");
        if (DateTime.TryParseExact((string?)written?.Attribute("value") ?? written?.Value.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            book.PremiereDate = DateTime.SpecifyKind(date, DateTimeKind.Utc);
            book.ProductionYear = date.Year;
        }
        else
        {
            book.ProductionYear = YearOf((string?)written?.Attribute("value")) ?? YearOf(written?.Value) ?? YearOf(published?.Child("year")?.Value);
        }

        return result;
    }

    private static string? NameOf(XElement person)
    {
        var name = string.Join(' ', new[] { "first-name", "middle-name", "last-name" }.Select(part => TextOf(person, part)).OfType<string>());
        return name.Length > 0 ? name : TextOf(person, "nickname");
    }

    private static string? GenreOf(string code)
    {
        if (code.Length == 0)
        {
            return null;
        }

        return _genres.TryGetValue(code.Split('_')[0], out var genre)
            ? genre
            : char.ToUpperInvariant(code[0]) + code[1..].Replace('_', ' ');
    }

    private static int? YearOf(string? text)
        => int.TryParse(text?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var year) && year is > 0 and < 10000 ? year : null;

    private static string? TextOf(XElement parent, string name) => parent.Child(name) is { } child ? TextOf(child) : null;

    /// <summary>The text of an element on one line.</summary>
    private static string? TextOf(XElement element)
        => string.Join(' ', element.Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)) is { Length: > 0 } text ? text : null;
}
