using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Tesserafin.Model.Drawing;

namespace Tesserafin.Providers.Books.Kindle;

/// <summary>
/// What a Kindle book (MOBI, AZW, AZW3) says of itself. Its shop may have locked the text, never this.
/// </summary>
/// <remarks>
/// The file is a Palm database: a list of records. The first one describes the book, in fields that follow
/// its header ("EXTH"), and the pictures are records too.
/// </remarks>
internal sealed class KindleFile
{
    private const int HeaderLength = 78;
    private const uint None = uint.MaxValue;

    /// <summary>More than any description or cover, less than what would hurt.</summary>
    private const long MaxRecordLength = 32 * 1024 * 1024;

    private readonly Stream _stream;
    private readonly uint[] _records;
    private readonly byte[] _description;
    private readonly Encoding _encoding;
    private readonly ILookup<uint, byte[]> _fields;

    private KindleFile(Stream stream, uint[] records, byte[] description)
    {
        _stream = stream;
        _records = records;
        _description = description;
        _encoding = Number(28) == 65001
            ? Encoding.UTF8
            : CodePagesEncodingProvider.Instance.GetEncoding(1252) ?? Encoding.Latin1;
        _fields = ReadFields().ToLookup(field => field.Type, field => field.Value);
    }

    /// <summary>
    /// Reads the description of a book.
    /// </summary>
    /// <param name="stream">The file, which stays in use until the cover is read.</param>
    /// <returns>The book, or null when the file is not one.</returns>
    public static KindleFile? Open(Stream stream)
    {
        var header = new byte[HeaderLength];
        if (stream.ReadAtLeast(header, header.Length, false) < header.Length
            || !header.AsSpan(60, 8).SequenceEqual("BOOKMOBI"u8))
        {
            return null;
        }

        var list = new byte[BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(76)) * 8];
        if (list.Length == 0 || stream.ReadAtLeast(list, list.Length, false) < list.Length)
        {
            return null;
        }

        var records = list.Chunk(8).Select(record => BinaryPrimitives.ReadUInt32BigEndian(record)).ToArray();
        var description = ReadRecord(stream, records, 0);
        return description is not null && description.AsSpan().Slice(Math.Min(16, description.Length)).StartsWith("MOBI"u8)
            ? new KindleFile(stream, records, description)
            : null;
    }

    /// <summary>Gets the title.</summary>
    /// <returns>The title, or null.</returns>
    public string? GetTitle()
        => GetTexts(503).FirstOrDefault()
            ?? Clean(_encoding.GetString(Part(_description, Number(84), Number(88))));

    /// <summary>Gets every value of a field.</summary>
    /// <param name="type">The number of the field.</param>
    /// <returns>The values that are not empty.</returns>
    public IEnumerable<string> GetTexts(uint type)
        => _fields[type].Select(value => Clean(_encoding.GetString(value))).OfType<string>();

    /// <summary>Gets the cover.</summary>
    /// <returns>The picture and its format, or null.</returns>
    public (byte[] Picture, ImageFormat Format)? GetCover()
    {
        var first = Number(108);
        var offset = _fields[201].Where(value => value.Length == 4).Select(value => BinaryPrimitives.ReadUInt32BigEndian(value)).FirstOrDefault(None);
        if (first == None || offset == None)
        {
            return null;
        }

        var picture = ReadRecord(_stream, _records, (long)first + offset);
        return picture is not null && GetFormat(picture) is { } format ? (picture, format) : null;
    }

    private static ImageFormat? GetFormat(ReadOnlySpan<byte> picture)
    {
        if (picture.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]))
        {
            return ImageFormat.Jpg;
        }

        if (picture.StartsWith((ReadOnlySpan<byte>)[0x89, (byte)'P', (byte)'N', (byte)'G']))
        {
            return ImageFormat.Png;
        }

        if (picture.StartsWith("GIF8"u8))
        {
            return ImageFormat.Gif;
        }

        return picture.StartsWith("BM"u8) ? ImageFormat.Bmp : null;
    }

    private static byte[]? ReadRecord(Stream stream, uint[] records, long index)
    {
        if (index >= records.Length)
        {
            return null;
        }

        var start = records[index];
        var end = index + 1 < records.Length ? records[index + 1] : stream.Length;
        if (start >= end || end > stream.Length || end - start > MaxRecordLength)
        {
            return null;
        }

        var record = new byte[end - start];
        stream.Position = start;
        stream.ReadExactly(record);
        return record;
    }

    private static ReadOnlySpan<byte> Part(byte[] bytes, long start, long length)
        => length >= 0 && start + length <= bytes.Length ? bytes.AsSpan((int)start, (int)length) : [];

    private static string? Clean(string text)
        => text.Trim('\0', ' ', '\r', '\n', '\t') is { Length: > 0 } clean ? clean : null;

    private uint Number(long offset)
        => Part(_description, offset, 4) is { Length: 4 } bytes ? BinaryPrimitives.ReadUInt32BigEndian(bytes) : None;

    private List<(uint Type, byte[] Value)> ReadFields()
    {
        var fields = new List<(uint Type, byte[] Value)>();
        var start = 16L + Number(20);
        if (!Part(_description, start, 4).SequenceEqual("EXTH"u8))
        {
            return fields;
        }

        var position = start + 12;
        for (var left = Number(start + 8); left > 0; left--)
        {
            var length = Number(position + 4);
            var value = Part(_description, position + 8, length - 8L);
            if (length < 8 || (value.IsEmpty && length > 8))
            {
                break;
            }

            fields.Add((Number(position), value.ToArray()));
            position += length;
        }

        return fields;
    }
}
