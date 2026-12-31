using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using Microsoft.Data.Sqlite;
using Tesserafin.Adoption.Capture;
using Tesserafin.Model.Adoption;

namespace Tesserafin.Adoption.Plex;

/// <summary>
/// Reads a copy of the library database of Plex.
/// </summary>
internal static class PlexDatabase
{
    private const int MaxItems = 250_000;
    private const int MaxUsers = 128;
    private const long OwnerId = 1;

    // The kinds of Plex: 1 is a film, 4 an episode, 10 a track. A deleted row waits for "Empty trash".
    private const string LibraryItems = " i.metadata_type IN (1, 4, 10) AND i.library_section_id IS NOT NULL AND i.deleted_at IS NULL ";

    /// <summary>
    /// Reads the accounts, the libraries, the items and the state of each account.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>What the file holds, or <c>null</c> when it is not the library database.</returns>
    public static Content? Read(string path, CancellationToken cancellationToken)
    {
        var options = new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false };
        using var connection = new SqliteConnection(options.ToString());
        try
        {
            connection.Open();

            // The file comes from another machine: nothing that it declares may run.
            using var guard = connection.CreateCommand();
            guard.CommandText = "PRAGMA trusted_schema = OFF; PRAGMA cell_size_check = ON;";
            guard.ExecuteNonQuery();

            return Rows(connection, "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = 'metadata_item_settings'", cancellationToken).Any()
                ? Read(connection, cancellationToken)
                : null;
        }
        catch (Exception exception) when (exception is SqliteException or InvalidCastException or InvalidOperationException or FormatException or OverflowException)
        {
            throw new CaptureException(AdoptionFailureReason.InvalidResponse);
        }
    }

    private static Content Read(SqliteConnection connection, CancellationToken cancellationToken)
    {
        var items = ReadItems(connection, cancellationToken);
        var states = ReadStates(connection, items, cancellationToken);

        // Plex keeps everybody who was ever invited: only who watched something is of use, and the owner.
        var users = new List<CapturedUser>();
        foreach (var row in Rows(connection, "SELECT id, name FROM accounts WHERE name <> '' ORDER BY id", cancellationToken))
        {
            var id = Id(row, 0);
            if (row.GetInt64(0) == OwnerId || states.ContainsKey(id))
            {
                users.Add(new CapturedUser(id, Text(row, 1, 512)!));
            }
        }

        if (users.Count is 0 or > MaxUsers)
        {
            throw new CaptureException(AdoptionFailureReason.LimitExceeded);
        }

        return new Content(
            users,
            ReadLibraries(connection, cancellationToken),
            [.. items.Values],
            users.ToDictionary(
                user => user.Id,
                user => states.GetValueOrDefault(user.Id, []).OrderBy(state => state.Key, StringComparer.Ordinal).Select(state => new CapturedState(state.Key, state.Value)).ToList(),
                StringComparer.Ordinal));
    }

    private static List<AdoptionSourceLibraryDto> ReadLibraries(SqliteConnection connection, CancellationToken cancellationToken)
    {
        var libraries = new Dictionary<long, (AdoptionSourceLibraryDto Library, List<string> Folders)>();
        const string Query = """
            SELECT s.id, s.name, s.section_type, l.root_path
            FROM library_sections s LEFT JOIN section_locations l ON l.library_section_id = s.id
            ORDER BY s.id, l.id
            """;
        foreach (var row in Rows(connection, Query, cancellationToken))
        {
            if (!libraries.TryGetValue(row.GetInt64(0), out var library))
            {
                var folders = new List<string>();
                var type = row.IsDBNull(2) ? 0 : row.GetInt64(2);
                library = (
                    new AdoptionSourceLibraryDto
                    {
                        Name = Text(row, 1, 512) ?? string.Empty,
                        CollectionType = type switch { 1 => "movies", 2 => "tvshows", 8 => "music", 13 => "photos", _ => null },
                        Locations = folders
                    },
                    folders);
                libraries.Add(row.GetInt64(0), library);
            }

            if (Text(row, 3, 8192) is { Length: > 0 } folder)
            {
                library.Folders.Add(folder);
            }

            if (libraries.Count > 512 || library.Folders.Count > 1024)
            {
                throw new CaptureException(AdoptionFailureReason.LimitExceeded);
            }
        }

        return [.. libraries.Values.Select(library => library.Library)];
    }

    private static Dictionary<long, CapturedItem> ReadItems(SqliteConnection connection, CancellationToken cancellationToken)
    {
        var providers = new Dictionary<long, Dictionary<string, string>>();
        const string ProviderQuery = "SELECT g.metadata_item_id, t.tag FROM tags t JOIN taggings g ON g.tag_id = t.id WHERE t.tag_type = 314";
        foreach (var row in Rows(connection, ProviderQuery, cancellationToken))
        {
            var parts = Text(row, 1, 512)?.Split("://", 2);
            var name = parts?[0] switch { "imdb" => "Imdb", "tmdb" => "Tmdb", "tvdb" => "Tvdb", _ => null };
            if (name is not null && parts is [_, { Length: > 0 } id] && !row.IsDBNull(0))
            {
                if (!providers.TryGetValue(row.GetInt64(0), out var ids))
                {
                    providers[row.GetInt64(0)] = ids = new(StringComparer.OrdinalIgnoreCase);
                }

                ids.TryAdd(name, id);
            }
        }

        var items = new Dictionary<long, CapturedItem>();
        var files = new HashSet<(string? Guid, string Path)>();
        const string Query = "SELECT i.id, i.metadata_type, i.title, i.guid, m.id, m.duration, p.file"
            + " FROM metadata_items i JOIN media_items m ON m.metadata_item_id = i.id JOIN media_parts p ON p.media_item_id = m.id"
            + " WHERE" + LibraryItems + "AND m.deleted_at IS NULL AND p.deleted_at IS NULL AND p.file <> ''"
            + " ORDER BY i.id, m.id, p.\"index\", p.id";
        var lastVersion = 0L;
        foreach (var row in Rows(connection, Query, cancellationToken))
        {
            // A film cut in several files is known by the first one, as here.
            if (row.GetInt64(4) == lastVersion)
            {
                continue;
            }

            lastVersion = row.GetInt64(4);

            // A folder that is in two libraries holds the same films twice, with the same state.
            var path = Text(row, 6, 8192)!;
            if (!files.Add((Text(row, 3, 512), path)))
            {
                continue;
            }

            var id = row.GetInt64(0);
            long? runTime = row.IsDBNull(5) || row.GetInt64(5) <= 0 ? null : checked(row.GetInt64(5) * TimeSpan.TicksPerMillisecond);
            if (items.TryGetValue(id, out var known))
            {
                items[id] = known with { OtherVersions = [.. known.OtherVersions ?? [], new CapturedVersion(path, runTime)] };
                continue;
            }

            if (items.Count == MaxItems)
            {
                throw new CaptureException(AdoptionFailureReason.LimitExceeded);
            }

            var type = row.GetInt64(1) switch { 1 => "Movie", 4 => "Episode", _ => "Audio" };
            items.Add(id, new CapturedItem(Id(row, 0), type, Text(row, 2, 4096), path, providers.GetValueOrDefault(id) ?? [], runTime));
        }

        return items;
    }

    private static Dictionary<string, Dictionary<string, AdoptionUserStateDto>> ReadStates(
        SqliteConnection connection,
        Dictionary<long, CapturedItem> items,
        CancellationToken cancellationToken)
    {
        var states = new Dictionary<string, Dictionary<string, AdoptionUserStateDto>>(StringComparer.Ordinal);

        // Plex remembers a film, not a file: the state counts for every library that holds the film.
        const string Query = "SELECT s.account_id, i.id, s.view_count, s.view_offset, s.last_viewed_at"
            + " FROM metadata_item_settings s JOIN metadata_items i ON i.guid = s.guid"
            + " WHERE" + LibraryItems + "AND s.guid <> '' AND s.account_id IS NOT NULL AND (s.view_count > 0 OR s.view_offset > 0)"
            + " ORDER BY s.last_viewed_at, s.id";
        foreach (var row in Rows(connection, Query, cancellationToken))
        {
            if (!items.ContainsKey(row.GetInt64(1)))
            {
                continue;
            }

            var user = Id(row, 0);
            if (!states.TryGetValue(user, out var mine))
            {
                states[user] = mine = new(StringComparer.Ordinal);
            }

            var count = row.IsDBNull(2) ? 0 : checked((int)Math.Max(0, row.GetInt64(2)));
            var position = row.IsDBNull(3) ? 0 : Math.Max(0, row.GetInt64(3));
            mine[Id(row, 1)] = new AdoptionUserStateDto
            {
                Played = count > 0,
                PlayCount = count,
                PlaybackPositionTicks = checked(position * TimeSpan.TicksPerMillisecond),
                LastPlayedDate = row.IsDBNull(4) || row.GetInt64(4) <= 0 ? null : DateTime.UnixEpoch.AddSeconds(row.GetInt64(4))
            };
        }

        return states;
    }

    private static IEnumerable<SqliteDataReader> Rows(SqliteConnection connection, string query, CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
#pragma warning disable CA2100 // The queries are the constants above.
        command.CommandText = query;
#pragma warning restore CA2100
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return reader;
        }
    }

    private static string Id(SqliteDataReader row, int column) => row.GetInt64(column).ToString(CultureInfo.InvariantCulture);

    private static string? Text(SqliteDataReader row, int column, int maxLength)
    {
        if (row.IsDBNull(column))
        {
            return null;
        }

        var value = row.GetString(column);
        return value.Length <= maxLength ? value : throw new CaptureException(AdoptionFailureReason.InvalidResponse);
    }

    /// <summary>
    /// What the database holds.
    /// </summary>
    /// <param name="Users">The accounts.</param>
    /// <param name="Libraries">The libraries.</param>
    /// <param name="Items">The items.</param>
    /// <param name="States">The state by account id.</param>
    internal sealed record Content(
        List<CapturedUser> Users,
        List<AdoptionSourceLibraryDto> Libraries,
        List<CapturedItem> Items,
        Dictionary<string, List<CapturedState>> States);
}
