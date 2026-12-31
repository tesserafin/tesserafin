using System;
using System.Buffers.Binary;

namespace Tesserafin.Drawing;

/// <summary>
/// Finds the picture that a camera stores, ready to show, in a RAW file.
/// </summary>
internal static class EmbeddedJpeg
{
    private static ReadOnlySpan<byte> Start => [0xFF, 0xD8, 0xFF];

    /// <summary>
    /// Finds the largest JPEG of a file. Every brand has its own container; the pictures in it are all alike.
    /// </summary>
    /// <param name="file">The content of the file.</param>
    /// <returns>Where the JPEG is, or <c>null</c> if there is none.</returns>
    public static Range? FindLargest(ReadOnlySpan<byte> file)
    {
        int? largest = null;
        long points = 0;
        var offset = 0;
        while (offset < file.Length)
        {
            var next = file[offset..].IndexOf(Start);
            if (next < 0)
            {
                break;
            }

            offset += next;
            if (CountPoints(file[offset..]) is var count && count > points)
            {
                (largest, points) = (offset, count);
            }

            offset += 2;
        }

        return largest is { } start ? start..(start + GetLength(file[start..])) : null;
    }

    /// <summary>
    /// Counts the points of a JPEG, which it says before its first scan.
    /// </summary>
    /// <returns>The count, or 0 if this is not a picture to show: the data of the sensor is often a lossless JPEG.</returns>
    private static long CountPoints(ReadOnlySpan<byte> jpeg)
    {
        long points = 0;
        var position = 2;
        while (position + 4 <= jpeg.Length && jpeg[position] == 0xFF)
        {
            var marker = jpeg[position + 1];
            if (marker == 0xFF)
            {
                position++;
                continue;
            }

            switch (marker)
            {
                case 0xDA:
                    return points;

                // Baseline, extended and progressive, with 8 bits for each colour.
                case 0xC0 or 0xC1 or 0xC2 when position + 9 <= jpeg.Length && jpeg[position + 4] == 8:
                    points = (long)BinaryPrimitives.ReadUInt16BigEndian(jpeg[(position + 5)..]) * BinaryPrimitives.ReadUInt16BigEndian(jpeg[(position + 7)..]);
                    break;

                case >= 0xC0 and <= 0xCF and not (0xC4 or 0xC8 or 0xCC):
                    return 0;
            }

            position += 2 + BinaryPrimitives.ReadUInt16BigEndian(jpeg[(position + 2)..]);
        }

        return 0;
    }

    /// <summary>
    /// Counts the bytes of a JPEG: the rest of the file is often much larger.
    /// </summary>
    private static int GetLength(ReadOnlySpan<byte> jpeg)
    {
        var position = 2;
        while (position + 2 <= jpeg.Length)
        {
            var next = jpeg[position..].IndexOf((byte)0xFF);
            if (next != 0)
            {
                // Between two markers there is a scan.
                position = next < 0 ? jpeg.Length : position + next;
                continue;
            }

            switch (jpeg[position + 1])
            {
                case 0xD9:
                    return position + 2;

                // Within a scan: a byte that is 0xFF, a restart, or filling.
                case 0x00 or (>= 0xD0 and <= 0xD7):
                    position += 2;
                    break;
                case 0xFF:
                    position++;
                    break;
                case var _ when position + 4 > jpeg.Length:
                    return jpeg.Length;
                default:
                    position += 2 + BinaryPrimitives.ReadUInt16BigEndian(jpeg[(position + 2)..]);
                    break;
            }
        }

        return jpeg.Length;
    }
}
