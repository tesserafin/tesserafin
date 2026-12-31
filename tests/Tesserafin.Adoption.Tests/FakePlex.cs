using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;

namespace Tesserafin.Adoption.Tests;

/// <summary>
/// An in-process stand-in for the three Plex endpoints the importer reads. The database holds the tables and
/// the columns of Plex 1.43 that the importer uses.
/// </summary>
internal sealed class FakePlex : HttpMessageHandler
{
    public const string Token = "fake-plex-token-for-tests";

    private const string Schema = """
        CREATE TABLE accounts (id INTEGER PRIMARY KEY, name varchar(255));
        CREATE TABLE library_sections (id INTEGER PRIMARY KEY, name varchar(255), section_type integer);
        CREATE TABLE section_locations (id INTEGER PRIMARY KEY, library_section_id integer, root_path varchar(255));
        CREATE TABLE metadata_items (id INTEGER PRIMARY KEY, library_section_id integer, metadata_type integer, guid varchar(255), title varchar(255), deleted_at dt_integer(8));
        CREATE TABLE media_items (id INTEGER PRIMARY KEY, metadata_item_id integer, duration integer, deleted_at dt_integer(8));
        CREATE TABLE media_parts (id INTEGER PRIMARY KEY, media_item_id integer, file varchar(255), "index" integer, deleted_at dt_integer(8));
        CREATE TABLE tags (id INTEGER PRIMARY KEY, tag varchar(255), tag_type integer);
        CREATE TABLE taggings (id INTEGER PRIMARY KEY, metadata_item_id integer, tag_id integer);
        CREATE TABLE metadata_item_settings (id INTEGER PRIMARY KEY, account_id integer, guid varchar(255), view_offset integer, view_count integer, last_viewed_at dt_integer(8));
        """;

    /// <summary>
    /// Two films, one of them in two versions, an episode in two files, a track, a trailer and a film in the trash.
    /// The films of library 1 are in library 2 as well.
    /// </summary>
    private const string Library = """
        INSERT INTO accounts VALUES (0, ''), (1, 'Owner'), (4242, 'Alice'), (4343, 'Invited once');
        INSERT INTO library_sections VALUES (1, 'Films', 1), (2, 'Family films', 1), (3, 'Series', 2), (4, 'Music', 8);
        INSERT INTO section_locations VALUES (1, 1, '/data/films'), (2, 1, '/data/films-4k'), (3, 2, '/data/films'), (4, 3, '/data/series'), (5, 4, '/data/music');
        INSERT INTO metadata_items VALUES
            (10, 1, 1, 'plex://movie/a', 'A', NULL), (11, 1, 1, 'local://11', 'B', NULL), (12, 2, 1, 'plex://movie/a', 'A', NULL),
            (13, 3, 2, 'plex://show/s', 'S', NULL), (14, 3, 4, 'plex://episode/e', 'E', NULL), (15, 4, 10, 'plex://track/t', 'T', NULL),
            (16, NULL, 12, 'iva://trailer', 'Trailer', NULL), (17, 1, 1, 'plex://movie/gone', 'Gone', 1798000000);
        INSERT INTO media_items VALUES
            (20, 10, 6000000, NULL), (21, 10, 6600000, NULL), (22, 11, NULL, NULL), (23, 12, 6000000, NULL),
            (24, 14, 1800000, NULL), (25, 15, 200000, NULL), (26, 16, 32000, NULL), (27, 17, 6000000, 1798000000);
        INSERT INTO media_parts VALUES
            (30, 20, '/data/films/A.mkv', NULL, NULL), (31, 21, '/data/films-4k/A.mkv', NULL, NULL), (32, 22, '/data/films/B.mkv', NULL, NULL),
            (33, 23, '/data/films/A.mkv', NULL, NULL), (34, 24, '/data/series/E.cd2.mkv', 1, NULL), (35, 24, '/data/series/E.cd1.mkv', 0, NULL),
            (36, 25, '/data/music/T.flac', NULL, NULL), (37, 26, '', NULL, NULL), (38, 27, '/data/films/Gone.mkv', NULL, 1798000000);
        INSERT INTO tags VALUES (40, 'tmdb://603', 314), (41, 'imdb://tt0133093', 314), (42, 'imdb://image.rating', 316), (43, 'plex://other', 314), (44, 'imdb', 314);
        INSERT INTO taggings VALUES (50, 10, 40), (51, 10, 41), (52, 10, 42), (53, 10, 43), (54, 10, 44);
        INSERT INTO metadata_item_settings VALUES
            (60, 1, 'plex://movie/a', NULL, 2, 1798734348), (61, 1, 'plex://show/s', NULL, 1, 1798734350), (62, 1, 'local://11', 90000, 0, 1798734349),
            (63, 4242, 'plex://episode/e', 120000, 1, 1798734281), (64, 4242, 'plex://movie/gone', NULL, 1, 1798734282), (65, 4343, 'plex://movie/a', NULL, 0, NULL);
        """;

    public string Identity { get; set; } = """{"MediaContainer":{"size":0,"claimed":true,"machineIdentifier":"555be3bd","version":"1.43.6.11212-fa660d0cd"}}""";

    public string Content { get; set; } = Schema + Library;

    public byte[]? Archive { get; set; }

    public List<HttpRequestMessage> Requests { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        var path = request.RequestUri!.AbsolutePath;
        if (path == "/identity")
        {
            return Answer(new StringContent(Identity, Encoding.UTF8, "application/json"));
        }

        if (!request.Headers.TryGetValues("X-Plex-Token", out var tokens) || string.Concat(tokens) != Token)
        {
            return new HttpResponseMessage(HttpStatusCode.Unauthorized);
        }

        return path switch
        {
            "/" => Answer(new StringContent("""{"MediaContainer":{"friendlyName":"Living room"}}""", Encoding.UTF8, "application/json")),
            "/diagnostics/databases" => Answer(new ByteArrayContent(Archive ?? await ZipAsync(Content, cancellationToken))),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound)
        };
    }

    private static HttpResponseMessage Answer(HttpContent content) => new(HttpStatusCode.OK) { Content = content };

    private static async Task<byte[]> ZipAsync(string content, CancellationToken cancellationToken)
    {
        var file = Path.GetTempFileName();
        try
        {
            using (var connection = new SqliteConnection($"Data Source={file};Pooling=False"))
            {
                await connection.OpenAsync(cancellationToken);
                using var command = connection.CreateCommand();
#pragma warning disable CA2100 // The text of the tests.
                command.CommandText = content;
#pragma warning restore CA2100
                await command.ExecuteNonQueryAsync(cancellationToken);
            }

            using var buffer = new MemoryStream();
            using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
            {
                using (var pictures = new StreamWriter(await zip.CreateEntry("databaseBackup.blobs.db-1").OpenAsync(cancellationToken)))
                {
                    await pictures.WriteAsync("pictures");
                }

                // A name that would leave the folder, if anything used it.
                using var library = await zip.CreateEntry("../databaseBackup.db-2").OpenAsync(cancellationToken);
                await library.WriteAsync(await File.ReadAllBytesAsync(file, cancellationToken), cancellationToken);
            }

            return buffer.ToArray();
        }
        finally
        {
            File.Delete(file);
        }
    }
}
