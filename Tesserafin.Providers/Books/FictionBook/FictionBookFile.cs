using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml;
using System.Xml.Linq;
using Tesserafin.Model.Drawing;

namespace Tesserafin.Providers.Books.FictionBook;

/// <summary>
/// What a FictionBook (FB2, alone or in an archive) says of itself: one XML document, with the description
/// before the text and the pictures after it.
/// </summary>
internal static class FictionBookFile
{
    private const int MaxCoverLength = 32 * 1024 * 1024;

    /// <summary>
    /// Whether the name is the one of a FictionBook.
    /// </summary>
    /// <param name="path">The path of the file.</param>
    /// <returns>Whether this can read it.</returns>
    public static bool Is(string path)
        => path.EndsWith(".fb2", StringComparison.OrdinalIgnoreCase) || IsArchive(path);

    /// <summary>
    /// Reads the description.
    /// </summary>
    /// <param name="path">The path of the file.</param>
    /// <returns>The description, or null.</returns>
    public static XElement? ReadDescription(string path) => Read(path, ReadDescription);

    /// <summary>
    /// Reads the cover.
    /// </summary>
    /// <param name="path">The path of the file.</param>
    /// <returns>The picture and its format, or null.</returns>
    public static (byte[] Picture, ImageFormat Format)? ReadCover(string path)
        => Read(path, reader =>
        {
            var name = ReadDescription(reader)?.Child("title-info")?.Child("coverpage")?.Child("image")?
                .Attributes().FirstOrDefault(attribute => attribute.Name.LocalName == "href")?.Value.TrimStart('#');
            if (string.IsNullOrEmpty(name))
            {
                return null;
            }

            while (reader.Read())
            {
                if (reader is { NodeType: XmlNodeType.Element, LocalName: "binary" } && reader.GetAttribute("id") == name)
                {
                    var format = GetFormat(reader.GetAttribute("content-type"));
                    return format is null ? null : ((byte[] Picture, ImageFormat Format)?)(ReadPicture(reader), format.Value);
                }
            }

            return null;
        });

    /// <summary>Gets the first child of that name, whatever its namespace: many files declare a wrong one.</summary>
    /// <param name="parent">The element.</param>
    /// <param name="name">The name of the child.</param>
    /// <returns>The child, or null.</returns>
    public static XElement? Child(this XElement parent, string name)
        => parent.Elements().FirstOrDefault(element => element.Name.LocalName == name);

    private static bool IsArchive(string path)
        => path.EndsWith(".fbz", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".fb2.zip", StringComparison.OrdinalIgnoreCase);

    private static T? Read<T>(string path, Func<XmlReader, T?> read)
    {
        using var stream = File.OpenRead(path);
        if (!IsArchive(path))
        {
            return Read(stream, read);
        }

        using var archive = new ZipArchive(stream);
        var entry = archive.Entries.FirstOrDefault(entry => entry.Name.EndsWith(".fb2", StringComparison.OrdinalIgnoreCase));
        if (entry is null)
        {
            return default;
        }

        using var book = entry.Open();
        return Read(book, read);
    }

    private static T? Read<T>(Stream stream, Func<XmlReader, T?> read)
    {
        using var reader = XmlReader.Create(stream, new XmlReaderSettings
        {
            CheckCharacters = false,
            DtdProcessing = DtdProcessing.Ignore,
            IgnoreComments = true,
            IgnoreProcessingInstructions = true,
            XmlResolver = null
        });
        return read(reader);
    }

    private static XElement? ReadDescription(XmlReader reader)
    {
        while (reader.Read())
        {
            if (reader is { NodeType: XmlNodeType.Element, LocalName: "description" })
            {
                return (XElement)XNode.ReadFrom(reader);
            }
        }

        return null;
    }

    private static byte[] ReadPicture(XmlReader reader)
    {
        using var picture = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = reader.ReadElementContentAsBase64(buffer, 0, buffer.Length)) > 0)
        {
            if (picture.Length + read > MaxCoverLength)
            {
                throw new InvalidDataException("The cover is too large.");
            }

            picture.Write(buffer, 0, read);
        }

        return picture.ToArray();
    }

    private static ImageFormat? GetFormat(string? type) => type?.Split(';')[0].Trim().ToLowerInvariant() switch
    {
        "image/jpeg" or "image/jpg" => ImageFormat.Jpg,
        "image/png" => ImageFormat.Png,
        "image/gif" => ImageFormat.Gif,
        "image/webp" => ImageFormat.Webp,
        _ => null
    };
}
