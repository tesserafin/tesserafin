using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Tesserafin.Adoption.Capture;
using Tesserafin.Model.Adoption;

namespace Tesserafin.Adoption.Jellyfin;

/// <summary>
/// Captures accounts, libraries, items and per-account state from Jellyfin 10.11.x or 12.x.
/// </summary>
/// <remarks>
/// The item inventory is read once, as the API key (no user). Per-account state is read with
/// three filtered queries (played, favourite, resumable), so the cost grows with what each account
/// has watched, not with the library size times the number of accounts. The server identity and
/// item total are read again at the end; any change refuses the capture.
/// </remarks>
internal static class JellyfinCapturer
{
    /// <summary>
    /// The most accounts one import covers.
    /// </summary>
    public const int MaxUsers = 64;

    /// <summary>
    /// The most items one import covers.
    /// </summary>
    public const int MaxItems = 250_000;

    /// <summary>
    /// The page size of item reads.
    /// </summary>
    public const int PageSize = 500;

    private const string PublicInfoPath = "/System/Info/Public";
    private const string LeafTypes = "Movie,Episode,Audio";

    /// <summary>
    /// Unless asked not to, Jellyfin can put a collection in the place of its films.
    /// </summary>
    private static readonly KeyValuePair<string, string> _keepFilmsOfCollections = new("collapseBoxSetItems", "false");

    private static readonly string[] _stateFilters = ["IsPlayed", "IsFavorite", "IsResumable"];

    /// <summary>
    /// Creates the reader of a Jellyfin server. Jellyfin 12.0 disables the legacy <c>X-Emby-Token</c>
    /// header and <c>api_key</c> query by default.
    /// </summary>
    /// <param name="client">The adoption named client.</param>
    /// <param name="baseUri">The validated server address.</param>
    /// <param name="apiKey">The validated API key.</param>
    /// <returns>The reader.</returns>
    public static SourceReader CreateReader(HttpClient client, Uri baseUri, string apiKey)
        => new(client, baseUri, new("Authorization", "MediaBrowser Token=\"" + apiKey + "\""), PublicInfoPath, "/Users", "/Library/VirtualFolders", "/Items");

    /// <summary>
    /// Runs a capture.
    /// </summary>
    /// <param name="reader">The reader.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The capture.</returns>
    /// <exception cref="CaptureException">The capture was refused.</exception>
    public static async Task<SourceCapture> CaptureAsync(SourceReader reader, CancellationToken cancellationToken)
    {
        var info = await ReadIdentityAsync(reader, cancellationToken).ConfigureAwait(false);

        var users = await reader.GetAsync<List<JellyfinWire.User>>("/Users", [], cancellationToken).ConfigureAwait(false);
        if (users.Count == 0 || users.Count > MaxUsers)
        {
            throw new CaptureException(AdoptionFailureReason.LimitExceeded);
        }

        var capturedUsers = new List<CapturedUser>(users.Count);
        foreach (var user in users)
        {
            Require(IsIdentity(user.Id) && IsIdentity(user.Name));
            capturedUsers.Add(new CapturedUser(user.Id!, user.Name!));
        }

        Require(capturedUsers.Select(u => u.Id).Distinct(StringComparer.Ordinal).Count() == capturedUsers.Count);

        var folders = await reader.GetAsync<List<JellyfinWire.VirtualFolder>>("/Library/VirtualFolders", [], cancellationToken).ConfigureAwait(false);
        Require(folders.Count <= 512);
        var libraries = new List<AdoptionSourceLibraryDto>(folders.Count);
        foreach (var folder in folders)
        {
            var locations = folder.Locations ?? [];
            Require(IsIdentity(folder.Name) && locations.Count <= 1024 && locations.All(l => !string.IsNullOrEmpty(l) && l.Length <= 8192));
            libraries.Add(new AdoptionSourceLibraryDto { Name = folder.Name!, CollectionType = folder.CollectionType, Locations = locations });
        }

        var (items, total) = await ReadInventoryAsync(reader, cancellationToken).ConfigureAwait(false);
        var known = items.Select(i => i.Id).ToHashSet(StringComparer.Ordinal);

        var states = new Dictionary<string, List<CapturedState>>(StringComparer.Ordinal);
        foreach (var user in capturedUsers.OrderBy(u => u.Id, StringComparer.Ordinal))
        {
            states[user.Id] = await ReadStatesAsync(reader, user.Id, known, cancellationToken).ConfigureAwait(false);
        }

        var after = await ReadIdentityAsync(reader, cancellationToken).ConfigureAwait(false);
        var finalTotal = await ReadTotalAsync(reader, cancellationToken).ConfigureAwait(false);
        if (after.Id != info.Id || after.Version != info.Version || finalTotal != total)
        {
            throw new CaptureException(AdoptionFailureReason.SourceChanged);
        }

        return new SourceCapture
        {
            ServerId = info.Id!,
            ServerName = info.ServerName,
            Version = info.Version!,
            Users = capturedUsers,
            Libraries = libraries,
            Items = items,
            States = states
        };
    }

    private static async Task<JellyfinWire.PublicInfo> ReadIdentityAsync(SourceReader reader, CancellationToken cancellationToken)
    {
        var info = await reader.GetAsync<JellyfinWire.PublicInfo>(PublicInfoPath, [], cancellationToken).ConfigureAwait(false);
        if (!string.Equals(info.ProductName, JellyfinSourceVersion.ProductName, StringComparison.Ordinal))
        {
            throw new CaptureException(AdoptionFailureReason.WrongServer);
        }

        if (!JellyfinSourceVersion.IsSupported(info.Version))
        {
            throw new CaptureException(AdoptionFailureReason.UnsupportedVersion);
        }

        Require(IsIdentity(info.Id));
        return info;
    }

    private static async Task<int> ReadTotalAsync(SourceReader reader, CancellationToken cancellationToken)
    {
        var page = await reader.GetAsync<JellyfinWire.ItemPage>("/Items", InventoryQuery(0, 0), cancellationToken).ConfigureAwait(false);
        return page.TotalRecordCount;
    }

    private static async Task<(List<CapturedItem> Items, int Total)> ReadInventoryAsync(SourceReader reader, CancellationToken cancellationToken)
    {
        var items = new List<CapturedItem>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        int? total = null;
        while (true)
        {
            var page = await reader.GetAsync<JellyfinWire.ItemPage>("/Items", InventoryQuery(items.Count, PageSize), cancellationToken).ConfigureAwait(false);
            if (page.TotalRecordCount is < 0 or > MaxItems)
            {
                throw new CaptureException(AdoptionFailureReason.LimitExceeded);
            }

            total ??= page.TotalRecordCount;
            if (total != page.TotalRecordCount)
            {
                throw new CaptureException(AdoptionFailureReason.SourceChanged);
            }

            var batch = page.Items ?? [];
            Require(batch.Count <= PageSize);
            foreach (var row in batch)
            {
                var item = ToItem(row);

                // A repeat means the order moved under us: the inventory is not a snapshot.
                if (!seen.Add(item.Id))
                {
                    throw new CaptureException(AdoptionFailureReason.SourceChanged);
                }

                items.Add(item);
            }

            if (items.Count == total)
            {
                return (items, total.Value);
            }

            if (batch.Count == 0 || items.Count > total)
            {
                throw new CaptureException(AdoptionFailureReason.SourceChanged);
            }
        }
    }

    private static async Task<List<CapturedState>> ReadStatesAsync(
        SourceReader reader,
        string userId,
        HashSet<string> known,
        CancellationToken cancellationToken)
    {
        var states = new Dictionary<string, AdoptionUserStateDto>(StringComparer.Ordinal);
        foreach (var filter in _stateFilters)
        {
            var read = 0;
            while (true)
            {
                var query = new List<KeyValuePair<string, string>>
                {
                    new("userId", userId),
                    new("recursive", "true"),
                    new("includeItemTypes", LeafTypes),
                    _keepFilmsOfCollections,
                    new("filters", filter),
                    new("enableUserData", "true"),
                    new("enableImages", "false"),
                    new("enableTotalRecordCount", "true"),
                    new("sortBy", "SortName"),
                    new("sortOrder", "Ascending"),
                    new("startIndex", read.ToString(CultureInfo.InvariantCulture)),
                    new("limit", PageSize.ToString(CultureInfo.InvariantCulture))
                };
                var page = await reader.GetAsync<JellyfinWire.ItemPage>("/Items", query, cancellationToken).ConfigureAwait(false);
                if (page.TotalRecordCount is < 0 or > MaxItems)
                {
                    throw new CaptureException(AdoptionFailureReason.LimitExceeded);
                }

                var batch = page.Items ?? [];
                Require(batch.Count <= PageSize);
                foreach (var row in batch)
                {
                    Require(IsIdentity(row.Id) && row.UserData is not null);
                    if (!known.Contains(row.Id!))
                    {
                        // The account sees an item the inventory did not list: the library moved.
                        throw new CaptureException(AdoptionFailureReason.SourceChanged);
                    }

                    var state = ToState(row.UserData!);
                    if (states.TryGetValue(row.Id!, out var previous) && previous != state)
                    {
                        throw new CaptureException(AdoptionFailureReason.SourceChanged);
                    }

                    states[row.Id!] = state;
                }

                read += batch.Count;
                if (read >= page.TotalRecordCount || batch.Count == 0)
                {
                    break;
                }
            }
        }

        return states
            .Where(pair => !pair.Value.IsEmpty)
            .OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => new CapturedState(pair.Key, pair.Value))
            .ToList();
    }

    private static List<KeyValuePair<string, string>> InventoryQuery(int startIndex, int limit) =>
    [
        new("recursive", "true"),
        new("includeItemTypes", LeafTypes),
        _keepFilmsOfCollections,
        new("fields", "Path,ProviderIds"),
        new("enableUserData", "false"),
        new("enableImages", "false"),
        new("enableTotalRecordCount", "true"),
        new("sortBy", "SortName"),
        new("sortOrder", "Ascending"),
        new("startIndex", startIndex.ToString(CultureInfo.InvariantCulture)),
        new("limit", limit.ToString(CultureInfo.InvariantCulture))
    ];

    private static CapturedItem ToItem(JellyfinWire.Item row)
    {
        Require(IsIdentity(row.Id) && IsIdentity(row.Type));
        Require(row.Name is null || row.Name.Length <= 4096);
        Require(row.Path is null || row.Path.Length <= 8192);
        Require(row.RunTimeTicks is null or >= 0);
        var providers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in row.ProviderIds ?? [])
        {
            if (string.IsNullOrEmpty(value))
            {
                continue;
            }

            // Two keys differing only by case would be ambiguous; refuse rather than pick one.
            Require(IsIdentity(key) && IsIdentity(value) && providers.TryAdd(key, value));
        }

        Require(providers.Count <= 64);
        return new CapturedItem(row.Id!, row.Type!, row.Name, row.Path, providers, row.RunTimeTicks);
    }

    private static AdoptionUserStateDto ToState(JellyfinWire.UserData data)
    {
        Require(data.PlaybackPositionTicks >= 0 && data.PlayCount >= 0);
        return new AdoptionUserStateDto
        {
            Played = data.Played,
            PlayCount = data.PlayCount,
            IsFavorite = data.IsFavorite,
            PlaybackPositionTicks = data.PlaybackPositionTicks,
            LastPlayedDate = data.LastPlayedDate?.UtcDateTime
        };
    }

    private static bool IsIdentity(string? value)
        => !string.IsNullOrEmpty(value) && value.Length <= 512 && !value.Any(char.IsControl);

    private static void Require(bool condition)
    {
        if (!condition)
        {
            throw new CaptureException(AdoptionFailureReason.InvalidResponse);
        }
    }
}
