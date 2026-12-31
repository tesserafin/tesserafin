using System;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Tesserafin.Adoption.Capture;
using Tesserafin.Model.Adoption;

namespace Tesserafin.Adoption.Plex;

/// <summary>
/// Captures accounts, libraries, items and per-account state from a Plex Media Server.
/// </summary>
/// <remarks>
/// Everything comes from the copy of its database that Plex gives to its owner ("Download database").
/// It is one consistent picture, and the only place that holds what the other accounts watched and
/// where they stopped: the listings of Plex only answer for the owner of the token.
/// The copy stays in the given folder for the time of the capture.
/// </remarks>
internal static class PlexCapturer
{
    /// <summary>
    /// The largest compressed copy accepted.
    /// </summary>
    public const long MaxArchiveBytes = 4L * 1024 * 1024 * 1024;

    /// <summary>
    /// The largest database accepted.
    /// </summary>
    public const long MaxDatabaseBytes = 16L * 1024 * 1024 * 1024;

    /// <summary>
    /// What has to stay free on the disk that holds the copy.
    /// </summary>
    public const long SpareDiskBytes = 1024 * 1024 * 1024;

    private const string IdentityPath = "/identity";
    private const string DatabasePath = "/diagnostics/databases";

    /// <summary>
    /// Creates the reader of a Plex server.
    /// </summary>
    /// <param name="client">The adoption named client.</param>
    /// <param name="baseUri">The validated server address.</param>
    /// <param name="token">The validated token.</param>
    /// <returns>The reader.</returns>
    public static SourceReader CreateReader(HttpClient client, Uri baseUri, string token)
        => new(client, baseUri, new("X-Plex-Token", token), IdentityPath, "/", DatabasePath);

    /// <summary>
    /// Runs the whole capture.
    /// </summary>
    /// <param name="reader">The source reader.</param>
    /// <param name="folder">An empty folder of the capture. The caller deletes it.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The capture.</returns>
    public static async Task<SourceCapture> CaptureAsync(SourceReader reader, string folder, CancellationToken cancellationToken)
    {
        var identity = await ReadIdentityAsync(reader, cancellationToken).ConfigureAwait(false);
        var server = await reader.GetAsync<PlexWire.Answer>("/", [], cancellationToken).ConfigureAwait(false);

        var archivePath = Path.Combine(folder, "plex.zip");
        var archive = new FileStream(archivePath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        await using (archive.ConfigureAwait(false))
        {
            await reader.DownloadAsync(DatabasePath, [], archive, Math.Min(MaxArchiveBytes, Room(folder)), cancellationToken).ConfigureAwait(false);
            await ExtractAsync(archive, folder, cancellationToken).ConfigureAwait(false);
        }

        foreach (var file in Directory.EnumerateFiles(folder, "*.db"))
        {
            if (PlexDatabase.Read(file, cancellationToken) is { } content)
            {
                return new SourceCapture
                {
                    ServerId = identity.MachineIdentifier!,
                    ServerName = server.MediaContainer?.FriendlyName,
                    Version = identity.Version!,
                    Users = content.Users,
                    Libraries = content.Libraries,
                    Items = content.Items,
                    States = content.States
                };
            }
        }

        throw new CaptureException(AdoptionFailureReason.InvalidResponse);
    }

    /// <summary>
    /// Whether the importer reads this Plex version, such as <c>1.43.6.11212-fa660d0cd</c>.
    /// </summary>
    /// <param name="version">The version.</param>
    /// <returns><c>true</c> for 1.40 and later.</returns>
    public static bool IsSupported(string? version)
        => Version.TryParse(version?.Split('-')[0], out var parsed) && parsed.Major == 1 && parsed.Minor >= 40;

    private static async Task<PlexWire.Container> ReadIdentityAsync(SourceReader reader, CancellationToken cancellationToken)
    {
        PlexWire.Answer answer;
        try
        {
            answer = await reader.GetAsync<PlexWire.Answer>(IdentityPath, [], cancellationToken).ConfigureAwait(false);
        }
        catch (CaptureException exception) when (exception.Reason is AdoptionFailureReason.InvalidResponse or AdoptionFailureReason.Unauthorized)
        {
            // Every Plex server answers this question to everybody.
            throw new CaptureException(AdoptionFailureReason.WrongServer);
        }

        if (answer.MediaContainer is not { MachineIdentifier: { Length: > 0 and <= 512 } } identity)
        {
            throw new CaptureException(AdoptionFailureReason.WrongServer);
        }

        return IsSupported(identity.Version) ? identity : throw new CaptureException(AdoptionFailureReason.UnsupportedVersion);
    }

    private static async Task ExtractAsync(Stream archive, string folder, CancellationToken cancellationToken)
    {
        try
        {
            using var zip = new ZipArchive(archive, ZipArchiveMode.Read, leaveOpen: true);
            var count = 0;
            foreach (var entry in zip.Entries)
            {
                // An older Plex also gives the database of its pictures.
                if (count == 4 || entry.FullName.Contains("blobs", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                // The name inside the archive is never a path here.
                var target = new FileStream(Path.Combine(folder, "plex-" + count++ + ".db"), FileMode.CreateNew, FileAccess.Write, FileShare.None);
                await using (target.ConfigureAwait(false))
                {
                    var source = await entry.OpenAsync(cancellationToken).ConfigureAwait(false);
                    await using (source.ConfigureAwait(false))
                    {
                        await source.CopyCappedAsync(target, Math.Min(MaxDatabaseBytes, Room(folder)), cancellationToken).ConfigureAwait(false);
                    }
                }
            }
        }
        catch (InvalidDataException)
        {
            throw new CaptureException(AdoptionFailureReason.InvalidResponse);
        }
    }

    private static long Room(string folder) => Math.Max(0, new DriveInfo(folder).AvailableFreeSpace - SpareDiskBytes);
}
