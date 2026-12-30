using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Web;

namespace Tesserafin.Adoption.Tests;

/// <summary>
/// An in-process stand-in for the four Jellyfin endpoints the importer reads.
/// </summary>
internal sealed class FakeJellyfin : HttpMessageHandler
{
    public const string Key = "fake-jellyfin-api-key-for-tests";

    public string ProductName { get; set; } = "Jellyfin Server";

    public string Version { get; set; } = "12.4.0";

    public string ServerId { get; set; } = "f00df00df00df00df00df00df00df00d";

    public List<(string Id, string Name)> Users { get; } = [];

    public List<(string Name, string[] Locations)> Folders { get; } = [];

    public List<FakeItem> Items { get; } = [];

    /// <summary>
    /// Gets the films of a collection. As in Jellyfin, a list without a filter holds the collection in their place.
    /// </summary>
    public HashSet<string> Collection { get; } = [];

    /// <summary>
    /// Gets per user and item: played, play count, favourite, position, last played.
    /// </summary>
    public Dictionary<(string User, string Item), (bool Played, int PlayCount, bool Favorite, long Position, string? LastPlayed)> States { get; } = [];

    public List<HttpRequestMessage> Requests { get; } = [];

    public Func<HttpRequestMessage, HttpResponseMessage?>? Override { get; set; }

    /// <summary>
    /// Gets or sets a hook run after each inventory page, to change the library mid-capture.
    /// </summary>
    public Action<int>? AfterInventoryPage { get; set; }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        var forced = Override?.Invoke(request);
        if (forced is not null)
        {
            return Task.FromResult(forced);
        }

        var path = request.RequestUri!.AbsolutePath;
        if (path.EndsWith("/System/Info/Public", StringComparison.Ordinal))
        {
            return Json(new { Id = ServerId, ServerName = "Maison", Version, ProductName });
        }

        if (!string.Equals(request.Headers.Authorization?.ToString(), "MediaBrowser Token=\"" + Key + "\"", StringComparison.Ordinal))
        {
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));
        }

        if (path.EndsWith("/Users", StringComparison.Ordinal))
        {
            return Json(Users.Select(u => new { u.Id, u.Name }));
        }

        if (path.EndsWith("/Library/VirtualFolders", StringComparison.Ordinal))
        {
            return Json(Folders.Select(f => new { f.Name, CollectionType = "movies", f.Locations }));
        }

        if (path.EndsWith("/Items", StringComparison.Ordinal))
        {
            var q = HttpUtility.ParseQueryString(request.RequestUri.Query);
            var start = int.Parse(q["startIndex"] ?? "0", System.Globalization.CultureInfo.InvariantCulture);
            var limit = int.Parse(q["limit"] ?? "100", System.Globalization.CultureInfo.InvariantCulture);
            var user = q["userId"];
            IEnumerable<FakeItem> rows = Items.OrderBy(i => i.Name, StringComparer.Ordinal);
            if (user is not null)
            {
                var filter = q["filters"];
                rows = rows.Where(i => States.TryGetValue((user, i.Id), out var s) && filter switch
                {
                    "IsPlayed" => s.Played,
                    "IsFavorite" => s.Favorite,
                    "IsResumable" => s.Position > 0,
                    _ => false
                });
            }
            else if (Collection.Count > 0 && q["collapseBoxSetItems"] != "false")
            {
                rows = rows.Where(i => !Collection.Contains(i.Id)).Append(new FakeItem("set", "BoxSet", "set", "/config/data/collections/set", [], null));
            }

            var list = rows.ToList();
            var page = list.Skip(start).Take(limit).Select(i => user is null
                ? (object)new { i.Id, i.Type, i.Name, i.Path, i.ProviderIds, i.RunTimeTicks }
                : new { i.Id, i.Type, i.Name, UserData = UserData(user, i.Id) }).ToList();
            var response = Json(new { Items = page, TotalRecordCount = list.Count, StartIndex = start });
            if (user is null && limit > 0)
            {
                AfterInventoryPage?.Invoke(start);
            }

            return response;
        }

        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    private object UserData(string user, string item)
    {
        var s = States[(user, item)];
        return new { PlaybackPositionTicks = s.Position, s.PlayCount, IsFavorite = s.Favorite, s.Played, LastPlayedDate = s.LastPlayed, Key = item };
    }

    private static Task<HttpResponseMessage> Json(object value)
        => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json")
        });

    internal sealed record FakeItem(string Id, string Type, string Name, string? Path, Dictionary<string, string> ProviderIds, long? RunTimeTicks);
}
