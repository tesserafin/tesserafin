using System;
using Tesserafin.Model.Drawing;

namespace Tesserafin.Providers.Books;

/// <summary>
/// The cover of a book, which its file often holds under no name or a wrong one.
/// </summary>
internal static class BookCover
{
    /// <summary>
    /// Gets the format of a picture from its first bytes.
    /// </summary>
    /// <param name="picture">The picture.</param>
    /// <returns>The format, or null when it is no picture that a browser draws.</returns>
    public static ImageFormat? GetFormat(ReadOnlySpan<byte> picture)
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

        if (picture.StartsWith("RIFF"u8) && picture.Length > 12 && picture[8..].StartsWith("WEBP"u8))
        {
            return ImageFormat.Webp;
        }

        return picture.StartsWith("BM"u8) ? ImageFormat.Bmp : null;
    }
}
