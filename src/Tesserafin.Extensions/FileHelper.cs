using System;
using System.IO;

namespace Tesserafin.Extensions;

/// <summary>
/// Provides helper functions for <see cref="File" />.
/// </summary>
public static class FileHelper
{
    /// <summary>
    /// Creates, or truncates a file in the specified path.
    /// </summary>
    /// <param name="path">The path and name of the file to create.</param>
    public static void CreateEmpty(string path)
    {
        using (File.OpenHandle(path, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
        {
        }
    }

    /// <summary>
    /// Replaces the contents of a file in one step. A crash, a full disk or a failed write leaves
    /// the previous contents whole, where writing in place would leave a truncated file.
    /// Meant for the server's own files: the replacement belongs to the user the server runs as.
    /// </summary>
    /// <param name="path">The path of the file to write. Its directory must exist.</param>
    /// <param name="contents">The new contents of the file.</param>
    public static void WriteAtomically(string path, ReadOnlySpan<byte> contents)
    {
        // Renaming over a symbolic link would replace the link, so write where it leads.
        var target = new FileInfo(path).LinkTarget is null
            ? path
            : File.ResolveLinkTarget(path, returnFinalTarget: true)!.FullName;

        // A rename is only atomic within one volume, so the new contents are staged next to the target.
        var staged = $"{target}.{Guid.NewGuid():N}.tmp";
        var isOnlyWholeCopy = false;
        try
        {
            WriteDurably(staged, FileMode.CreateNew, contents, GetUnixMode(target));
            try
            {
                File.Move(staged, target, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && File.Exists(target))
            {
                // A file mounted on its own into a container can be written but not replaced.
                isOnlyWholeCopy = true;
                WriteDurably(target, FileMode.Create, contents, mode: null);
                isOnlyWholeCopy = false;
            }
        }
        finally
        {
            if (!isOnlyWholeCopy)
            {
                // Does nothing after a successful rename.
                File.Delete(staged);
            }
        }
    }

    /// <summary>
    /// Copies a file whose contents cannot be read next to itself, so that saving over it does not
    /// destroy what its owner may still want to recover.
    /// </summary>
    /// <param name="path">The path of the damaged file.</param>
    /// <returns>The path of the copy.</returns>
    public static string KeepDamagedCopy(string path)
    {
        var copy = path + ".damaged";
        File.Copy(path, copy, overwrite: true);
        return copy;
    }

    private static UnixFileMode? GetUnixMode(string path)
        => OperatingSystem.IsWindows() || !File.Exists(path) ? null : File.GetUnixFileMode(path);

    private static void WriteDurably(string path, FileMode fileMode, ReadOnlySpan<byte> contents, UnixFileMode? mode)
    {
        var options = new FileStreamOptions
        {
            Mode = fileMode,
            Access = FileAccess.Write,
            Share = FileShare.None
        };

        if (mode is not null && !OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = mode;
        }

        using var stream = new FileStream(path, options);
        if (mode is not null && !OperatingSystem.IsWindows())
        {
            // The mode given at creation went through the umask.
            File.SetUnixFileMode(stream.SafeFileHandle, mode.Value);
        }

        stream.Write(contents);
        stream.Flush(flushToDisk: true);
    }
}
