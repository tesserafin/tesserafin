using System;
using System.Buffers.Binary;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using AsyncKeyedLock;
using Tesserafin.Controller.MediaEncoding;
using Tesserafin.Model.Drawing;

namespace Tesserafin.Drawing;

/// <summary>
/// Makes a JPEG of the photos that the image encoder cannot open.
/// </summary>
internal sealed class PhotoConverter(IMediaEncoder mediaEncoder) : IDisposable
{
    /// <summary>
    /// The files of the sensors of cameras. They hold a picture made by the camera itself.
    /// </summary>
    private static readonly FrozenSet<string> _raw = FrozenSet.ToFrozenSet(
        ["arw", "cr2", "cr3", "crw", "dng", "erf", "nef", "nrw", "orf", "pef", "raf", "rw2", "rwl", "srw"],
        StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// What FFmpeg opens.
    /// </summary>
    private static readonly FrozenSet<string> _decoded = FrozenSet.ToFrozenSet(
        ["avif", "heic", "heif", "hif", "j2k", "jp2", "tif", "tiff"],
        StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenSet<string> _heif = FrozenSet.ToFrozenSet(["avif", "heic", "heif", "hif"], StringComparer.OrdinalIgnoreCase);

    // These files are read whole.
    private readonly AsyncNonKeyedLocker _reading = new(2);
    private readonly AsyncKeyedLocker<string> _converting = new(StringComparer.Ordinal);

    /// <summary>
    /// Gets the extensions of the files that are converted.
    /// </summary>
    public static IEnumerable<string> Formats => [.. _raw, .. _decoded];

    /// <summary>
    /// Whether a photo has to be converted before the image encoder can open it.
    /// </summary>
    /// <param name="path">The photo.</param>
    /// <returns><c>true</c> if it has to.</returns>
    public static bool Converts(string path) => GetFormat(path) is var format && (_raw.Contains(format) || _decoded.Contains(format));

    /// <summary>
    /// Makes the JPEG of a photo, unless it is there.
    /// </summary>
    /// <param name="path">The photo.</param>
    /// <param name="orientation">Which way up the photo is, if that is known.</param>
    /// <param name="target">The JPEG to write.</param>
    /// <returns>A task that ends when the JPEG is there.</returns>
    public async Task ConvertAsync(string path, ImageOrientation? orientation, string target)
    {
        using var turn = await _converting.LockAsync(target).ConfigureAwait(false);
        if (File.Exists(target))
        {
            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var partial = target + ".partial.jpg";
        try
        {
            if (_raw.Contains(GetFormat(path)))
            {
                using var place = await _reading.LockAsync().ConfigureAwait(false);
                var file = await File.ReadAllBytesAsync(path).ConfigureAwait(false);
                var picture = EmbeddedJpeg.FindLargest(file) ?? throw new InvalidDataException($"No picture in {path}");
                await WriteAsync(partial, file.AsMemory(picture), orientation, profile: default).ConfigureAwait(false);
            }
            else
            {
                await mediaEncoder.ConvertImage(path, partial).ConfigureAwait(false);
                using var place = await _reading.LockAsync().ConfigureAwait(false);
                var jpeg = await File.ReadAllBytesAsync(partial).ConfigureAwait(false);
                var profile = _heif.Contains(GetFormat(path)) ? await ReadHeifProfileAsync(path).ConfigureAwait(false) : default;
                await WriteAsync(partial, jpeg, orientation, profile).ConfigureAwait(false);
            }

            File.Move(partial, target, overwrite: true);
        }
        finally
        {
            File.Delete(partial);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _reading.Dispose();
        _converting.Dispose();
    }

    private static string GetFormat(string path) => Path.GetExtension(path).TrimStart('.');

    /// <summary>
    /// Writes a JPEG that says which way up it is and what its colours are.
    /// </summary>
    private static async Task WriteAsync(string path, ReadOnlyMemory<byte> jpeg, ImageOrientation? orientation, ReadOnlyMemory<byte> profile)
    {
        var file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        await using (file.ConfigureAwait(false))
        {
            await file.WriteAsync(jpeg[..2]).ConfigureAwait(false);
            if (orientation.HasValue)
            {
                await file.WriteAsync(Exif(orientation.Value)).ConfigureAwait(false);
            }

            if (profile.Length is > 0 and < 65500)
            {
                byte[] header = [0xFF, 0xE2, 0, 0, .. "ICC_PROFILE\0"u8, 1, 1];
                BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(2), (ushort)(header.Length - 2 + profile.Length));
                await file.WriteAsync(header).ConfigureAwait(false);
                await file.WriteAsync(profile).ConfigureAwait(false);
            }

            await file.WriteAsync(jpeg[2..]).ConfigureAwait(false);
        }
    }

    private static byte[] Exif(ImageOrientation orientation) =>
    [
        0xFF, 0xE1, 0, 34, .. "Exif\0\0"u8,
        .. "MM\0*"u8, 0, 0, 0, 8, // The first directory follows.
        0, 1, 0x01, 0x12, 0, 3, 0, 0, 0, 1, 0, (byte)orientation, 0, 0, // One entry: the orientation, a short.
        0, 0, 0, 0 // No other directory.
    ];

    /// <summary>
    /// Reads the colour profile of a HEIF photo, which FFmpeg does not write. That of an iPhone has more
    /// colours than a screen is thought to have, and they fade without it.
    /// </summary>
    private static async Task<ReadOnlyMemory<byte>> ReadHeifProfileAsync(string path)
    {
        // The box starts with its length, on 4 bytes. It is before the picture or after it.
        var file = await File.ReadAllBytesAsync(path).ConfigureAwait(false);
        var box = file.AsSpan().IndexOf("colrprof"u8);
        if (box < 4)
        {
            return default;
        }

        var length = BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(box - 4));
        return length > 12 && box - 4 + length <= file.Length ? file.AsMemory(box + 8, (int)length - 12) : default;
    }
}
