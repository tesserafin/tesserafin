using System;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Tesserafin.Model.Querying;
using Xunit;

namespace Tesserafin.Server.Integration.Tests;

/// <summary>
/// A page of ten items is read with the statements of a page of two. A statement for each item makes the pages of a
/// large library slow, however fast each of them is.
/// </summary>
public sealed partial class PageStatementsTests(LibraryPagesFactory factory) : IClassFixture<LibraryPagesFactory>
{
    // Still read for each item: no client asks for them in a list.
    private static readonly ItemFields[] _readForEachItem = [ItemFields.ItemCounts, ItemFields.LocalTrailerCount, ItemFields.MediaSources, ItemFields.MediaStreams, ItemFields.SpecialFeatureCount];

    private static readonly string _fields = string.Join(',', Enum.GetValues<ItemFields>().Except(_readForEachItem));

    [Theory]
    [InlineData("Items?includeItemTypes=Movie&")]
    [InlineData("Items?includeItemTypes=Series&")]
    [InlineData("Items?includeItemTypes=Season&")]
    [InlineData("Items?includeItemTypes=Episode&")]
    [InlineData("Items?includeItemTypes=MusicAlbum&")]
    [InlineData("Items?includeItemTypes=Audio&")]
    [InlineData("Items?includeItemTypes=Playlist&")]
    [InlineData("Items?includeItemTypes=BoxSet&")]
    [InlineData("Artists?")]
    [InlineData("Artists/AlbumArtists?")]
    [InlineData("Genres?")]
    [InlineData("Persons?")]
    [InlineData("Studios?")]
    public async Task Page_IsReadWithTheSameStatements_WhateverItsLength(string list)
    {
        // The first page reads what they share, such as the user and the libraries.
        await ReadAsync(list, 0, 1);
        var few = await ReadAsync(list, 1, 2);
        var many = await ReadAsync(list, 3, 10);

        Assert.Empty(many.CountBy(statement => statement).Except(few.CountBy(statement => statement)).Select(repeated => $"{repeated.Value} times: {repeated.Key}"));
    }

    private async Task<string[]> ReadAsync(string list, int start, int count)
    {
        using var client = factory.CreateSignedInClient();
        factory.Statements.Clear();
        using var page = JsonDocument.Parse(await client.GetStringAsync($"{list}recursive=true&sortBy=SortName&startIndex={start}&limit={count}&fields={_fields}", TestContext.Current.CancellationToken));
        Assert.Equal(count, page.RootElement.GetProperty("Items").GetArrayLength());

        // A list of ids has a parameter for each of them.
        return [.. factory.Statements.Select(statement => Parameters().Replace(statement, "@…"))];
    }

    [GeneratedRegex(@"@\w+(, @\w+)*")]
    private static partial Regex Parameters();
}
