using System;
using System.Collections.Generic;
using System.Linq;
using Tesserafin.Adoption.Jellyfin;
using Tesserafin.Adoption.Planning;
using Tesserafin.Controller.Adoption;
using Tesserafin.Model.Adoption;
using Xunit;

namespace Tesserafin.Adoption.Tests;

/// <summary>
/// The #326/#331 planning rules, ported, plus the RFC-0010 changes (fifth field, account creation).
/// </summary>
public sealed class AdoptionPlannerTests
{
    private const long Minute = TimeSpan.TicksPerMinute;

    private static readonly Guid _alice = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
    private static readonly Guid _bob = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002");
    private static readonly Guid _film = Guid.Parse("11111111-0000-0000-0000-000000000001");
    private static readonly Guid _second = Guid.Parse("11111111-0000-0000-0000-000000000002");
    private static readonly DateTime _played = new(2026, 11, 2, 20, 30, 0, DateTimeKind.Utc);

    [Fact]
    public void ImportsIntoEmptyTarget_WithAllFiveFields()
    {
        var capture = Capture(("j1", "film", "/srv/films/A/a.mkv"), State("j1", "film", position: 2 * Minute, lastPlayed: _played));
        var plan = Build(capture, [Target(_film, "/library/films/A/a.mkv")], Map(("j1", _alice)), Paths(("/srv/films", "/library/films")));

        var record = Assert.Single(plan.Records);
        Assert.Equal(AdoptionRecordStatus.Import, record.Status);
        Assert.Equal(AdoptionRecordCategory.Import, record.Category);
        Assert.Equal(_film, record.TargetItemId);
        Assert.Equal("/library/films/A/a.mkv", record.MappedPath);
        Assert.Equal(_played, record.SourceState!.LastPlayedDate);
        Assert.Equal(1, Assert.Single(plan.Accounts).Import);
    }

    [Fact]
    public void TwoSourceItemsOnOneTargetFile_ImportNeither()
    {
        var capture = Capture(("j1", "film", "/srv/films/A/a.mkv"), State("j1", "film", played: true));
        capture.Items.Add(Item("copy", "/srv/films-archive/A/a.mkv"));
        capture.States["j1"].Add(new CapturedState("copy", new AdoptionUserStateDto { Played = true, PlayCount = 1 }));

        var plan = Build(
            capture,
            [Target(_film, "/library/films/A/a.mkv")],
            Map(("j1", _alice)),
            Paths(("/srv/films", "/library/films"), ("/srv/films-archive", "/library/films")));

        Assert.All(plan.Records, r => Assert.Equal(AdoptionRecordStatus.AmbiguousSourcePath, r.Status));
        Assert.All(plan.Records, r => Assert.Equal(AdoptionRecordCategory.Unmatched, r.Category));
    }

    [Fact]
    public void DifferentTargetPosition_IsAConflictAndKept()
    {
        var capture = Capture(("j1", "film", "/m/a.mkv"), State("j1", "film", position: 2 * Minute));
        var existing = new AdoptionUserStateDto { PlaybackPositionTicks = 5 * Minute };
        var plan = Build(capture, [Target(_film, "/m/a.mkv")], Map(("j1", _alice)), [], (_alice, _film, existing));

        var record = Assert.Single(plan.Records);
        Assert.Equal(AdoptionRecordStatus.TargetStateConflict, record.Status);
        Assert.Equal(existing, record.TargetState);
    }

    [Fact]
    public void AgreeingButNonEmptyTarget_IsNeverMerged()
    {
        var capture = Capture(("j1", "film", "/m/a.mkv"), State("j1", "film", favorite: true, played: true));
        var plan = Build(capture, [Target(_film, "/m/a.mkv")], Map(("j1", _alice)), [], (_alice, _film, new AdoptionUserStateDto { IsFavorite = true }));

        Assert.Equal(AdoptionRecordStatus.NonemptyTargetNotSupported, Assert.Single(plan.Records).Status);
    }

    [Fact]
    public void IdenticalTarget_IsUnchanged()
    {
        var state = new AdoptionUserStateDto { IsFavorite = true };
        var capture = Capture(("j1", "film", "/m/a.mkv"), new CapturedState("film", state));
        var plan = Build(capture, [Target(_film, "/m/a.mkv")], Map(("j1", _alice)), [], (_alice, _film, state));

        Assert.Equal(AdoptionRecordStatus.Unchanged, Assert.Single(plan.Records).Status);
        Assert.Equal(AdoptionRecordCategory.Ignored, plan.Records[0].Category);
    }

    [Fact]
    public void NewAccount_HasEmptyTargetAndReadsNoState()
    {
        var capture = Capture(("j1", "film", "/m/a.mkv"), State("j1", "film", played: true));
        var mapping = new ValidatedMapping(
            new Dictionary<string, AdoptionUserMappingDto> { ["j1"] = new() { SourceUserId = "j1", Action = AdoptionUserAction.Create, NewAccountName = "Claire" } },
            []);
        var states = new RecordingStates();

        var plan = AdoptionPlanner.Build(capture, [Target(_film, "/m/a.mkv")], mapping, states);

        Assert.Equal(AdoptionRecordStatus.Import, Assert.Single(plan.Records).Status);
        Assert.Empty(states.Calls);
        Assert.Equal("Claire", plan.Accounts[0].NewAccountName);
    }

    [Fact]
    public void SkippedAccount_IsIgnored()
    {
        var capture = Capture(("j1", "film", "/m/a.mkv"), State("j1", "film", played: true));
        var mapping = new ValidatedMapping(
            new Dictionary<string, AdoptionUserMappingDto> { ["j1"] = new() { SourceUserId = "j1", Action = AdoptionUserAction.Skip } },
            []);

        var plan = AdoptionPlanner.Build(capture, [Target(_film, "/m/a.mkv")], mapping, new RecordingStates());

        Assert.Equal(AdoptionRecordStatus.UserSkipped, Assert.Single(plan.Records).Status);
    }

    [Fact]
    public void NoPathMatch_WithSharedProvider_NeedsReview()
    {
        var capture = Capture(("j1", "film", "/m/a.mkv"), State("j1", "film", played: true));
        capture.Items[0] = capture.Items[0] with { ProviderIds = new Dictionary<string, string> { ["Tmdb"] = "42" } };
        var target = Target(_film, "/elsewhere/b.mkv") with { ProviderIds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["tmdb"] = "42" } };

        var plan = Build(capture, [target], Map(("j1", _alice)), []);

        var record = Assert.Single(plan.Records);
        Assert.Equal(AdoptionRecordStatus.ProviderReview, record.Status);
        Assert.Equal([_film], record.CandidateItemIds!);
    }

    [Fact]
    public void NoPathMatch_NoProvider_IsUnmatched()
    {
        var capture = Capture(("j1", "film", "/m/a.mkv"), State("j1", "film", played: true));
        var plan = Build(capture, [Target(_film, "/elsewhere/b.mkv")], Map(("j1", _alice)), []);

        Assert.Equal(AdoptionRecordStatus.ItemUnmatched, Assert.Single(plan.Records).Status);
    }

    [Fact]
    public void TwoTargetItemsOnOnePath_AreAmbiguous()
    {
        var capture = Capture(("j1", "film", "/m/a.mkv"), State("j1", "film", played: true));
        var plan = Build(capture, [Target(_film, "/m/a.mkv"), Target(_second, "/m/a.mkv")], Map(("j1", _alice)), []);

        Assert.Equal(AdoptionRecordStatus.AmbiguousPath, Assert.Single(plan.Records).Status);
    }

    [Fact]
    public void PathMatchWithDisagreeingProvider_IsAConflict()
    {
        var capture = Capture(("j1", "film", "/m/a.mkv"), State("j1", "film", played: true));
        capture.Items[0] = capture.Items[0] with { ProviderIds = new Dictionary<string, string> { ["Imdb"] = "tt1" } };
        var target = Target(_film, "/m/a.mkv") with { ProviderIds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["imdb"] = "tt2" } };

        var plan = Build(capture, [target], Map(("j1", _alice)), []);

        Assert.Equal(AdoptionRecordStatus.ProviderConflict, Assert.Single(plan.Records).Status);
    }

    [Theory]
    [InlineData(70L * Minute, 70L * Minute, AdoptionRecordStatus.Import)]
    [InlineData(70L * Minute, (70L * Minute) + (TimeSpan.TicksPerSecond / 2), AdoptionRecordStatus.Import)]
    [InlineData(70L * Minute, (70L * Minute) + (2 * TimeSpan.TicksPerSecond), AdoptionRecordStatus.ResumeRuntimeConflict)]
    [InlineData(1L * Minute, 1L * Minute, AdoptionRecordStatus.ResumeRuntimeConflict)]
    public void ResumePosition_NeedsMatchingRuntimeAndToFitBeforeTheEnd(long sourceRuntime, long targetRuntime, AdoptionRecordStatus expected)
    {
        var capture = Capture(("j1", "film", "/m/a.mkv"), State("j1", "film", position: 2 * Minute));
        capture.Items[0] = capture.Items[0] with { RunTimeTicks = sourceRuntime };
        var target = Target(_film, "/m/a.mkv") with { RunTimeTicks = targetRuntime };

        var plan = Build(capture, [target], Map(("j1", _alice)), []);

        Assert.Equal(expected, Assert.Single(plan.Records).Status);
    }

    [Fact]
    public void ResumePosition_WithUnknownTargetRuntime_IsAConflict()
    {
        var capture = Capture(("j1", "film", "/m/a.mkv"), State("j1", "film", position: 2 * Minute));
        var plan = Build(capture, [Target(_film, "/m/a.mkv") with { RunTimeTicks = null }], Map(("j1", _alice)), []);

        Assert.Equal(AdoptionRecordStatus.ResumeRuntimeUnknown, Assert.Single(plan.Records).Status);
    }

    [Fact]
    public void Folders_AreNeverMatched()
    {
        var capture = Capture(("j1", "film", "/m/a.mkv"), State("j1", "film", played: true));
        capture.Items[0] = capture.Items[0] with { Type = "Series" };

        var plan = Build(capture, [Target(_film, "/m/a.mkv")], Map(("j1", _alice)), []);

        Assert.Equal(AdoptionRecordStatus.UnsupportedItem, Assert.Single(plan.Records).Status);
    }

    [Fact]
    public void TwoAccounts_GetTheirOwnTargetState()
    {
        var capture = Capture(("j1", "film", "/m/a.mkv"), State("j1", "film", position: Minute));
        capture.Users.Add(new CapturedUser("j2", "Bob"));
        capture.States["j2"] = [new CapturedState("film", new AdoptionUserStateDto { PlaybackPositionTicks = 3 * Minute })];

        var plan = Build(capture, [Target(_film, "/m/a.mkv")], Map(("j1", _alice), ("j2", _bob)), [], (_bob, _film, new AdoptionUserStateDto { PlaybackPositionTicks = Minute }));

        Assert.Equal(AdoptionRecordStatus.Import, plan.Records.Single(r => r.SourceUserId == "j1").Status);
        Assert.Equal(AdoptionRecordStatus.TargetStateConflict, plan.Records.Single(r => r.SourceUserId == "j2").Status);
    }

    [Fact]
    public void Validator_RefusesTwoAccountsIntoOne()
    {
        var capture = Capture(("j1", "film", "/m/a.mkv"));
        capture.Users.Add(new CapturedUser("j2", "Bob"));
        var mapping = new AdoptionMappingDto
        {
            Users =
            [
                new() { SourceUserId = "j1", Action = AdoptionUserAction.Map, TargetUserId = _alice },
                new() { SourceUserId = "j2", Action = AdoptionUserAction.Map, TargetUserId = _alice }
            ]
        };

        var ex = Assert.Throws<AdoptionRequestException>(() => AdoptionMappingValidator.Validate(mapping, capture, [new TargetUser(_alice, "alice")]));
        Assert.Equal("mapping-user-duplicate-target", ex.Code);
    }

    [Theory]
    [InlineData("alice", "mapping-user-name-taken")]
    [InlineData("ALICE", "mapping-user-name-taken")]
    [InlineData(" trailing ", "mapping-user-name-invalid")]
    [InlineData("a/b", "mapping-user-name-invalid")]
    public void Validator_RefusesBadNewAccountNames(string name, string code)
    {
        var capture = Capture(("j1", "film", "/m/a.mkv"));
        var mapping = new AdoptionMappingDto { Users = [new() { SourceUserId = "j1", Action = AdoptionUserAction.Create, NewAccountName = name }] };

        var ex = Assert.Throws<AdoptionRequestException>(() => AdoptionMappingValidator.Validate(mapping, capture, [new TargetUser(_alice, "alice")]));
        Assert.Equal(code, ex.Code);
    }

    [Fact]
    public void Validator_RefusesAMissingAccount()
    {
        var capture = Capture(("j1", "film", "/m/a.mkv"));
        var ex = Assert.Throws<AdoptionRequestException>(() => AdoptionMappingValidator.Validate(new AdoptionMappingDto(), capture, []));
        Assert.Equal("mapping-user-missing", ex.Code);
    }

    [Theory]
    [InlineData("relative/path")]
    [InlineData("/srv/../etc")]
    [InlineData("")]
    public void Validator_RefusesUnsafePrefixes(string source)
    {
        var capture = Capture(("j1", "film", "/m/a.mkv"));
        var mapping = new AdoptionMappingDto
        {
            Users = [new() { SourceUserId = "j1", Action = AdoptionUserAction.Skip }],
            Paths = [new() { Source = source, Target = "/library" }]
        };

        var ex = Assert.Throws<AdoptionRequestException>(() => AdoptionMappingValidator.Validate(mapping, capture, []));
        Assert.Equal("mapping-path-invalid", ex.Code);
    }

    [Theory]
    [InlineData(@"D:\Films\A\a.mkv", "D:/Films/A/a.mkv")]
    [InlineData("/srv/films/", "/srv/films")]
    [InlineData("/", "/")]
    [InlineData("films/a.mkv", null)]
    [InlineData("/srv/./a.mkv", null)]
    public void Paths_AreCanonical(string input, string? expected)
        => Assert.Equal(expected, AdoptionPaths.Canonical(input));

    [Fact]
    public void Paths_LongestPrefixWins_AndPrefixMatchesWholeSegments()
    {
        var prefixes = AdoptionPaths.ValidatePrefixes([new() { Source = "/srv", Target = "/x" }, new() { Source = "/srv/films", Target = "/library/films" }]);

        Assert.Equal("/library/films/a.mkv", AdoptionPaths.Remap("/srv/films/a.mkv", prefixes));
        Assert.Equal("/x/films-archive/a.mkv", AdoptionPaths.Remap("/srv/films-archive/a.mkv", prefixes));
        Assert.Equal("/other/a.mkv", AdoptionPaths.Remap("/other/a.mkv", prefixes));
    }

    [Fact]
    public void Suggester_FindsTheLibraryFolderPair_AndMapsAccountsByName()
    {
        var capture = Capture(("j1", "film", "/srv/films/A/a.mkv"));
        capture.Users[0] = new CapturedUser("j1", "Alice");
        capture.Users.Add(new CapturedUser("j2", "Bob"));
        capture.Items.Add(Item("other", "/srv/films/B/b.mkv"));
        capture.Libraries.Add(new AdoptionSourceLibraryDto { Name = "Films", Locations = ["/srv/films"] });

        var suggestion = AdoptionMappingSuggester.Suggest(
            capture,
            [Target(_film, "/library/films/A/a.mkv"), Target(_second, "/library/films/B/b.mkv")],
            [new TargetUser(_alice, "alice")]);

        var path = Assert.Single(suggestion.Paths);
        Assert.Equal("/srv/films", path.Source);
        Assert.Equal("/library/films", path.Target);
        Assert.Equal(AdoptionUserAction.Map, suggestion.Users.Single(u => u.SourceUserId == "j1").Action);
        Assert.Equal(_alice, suggestion.Users.Single(u => u.SourceUserId == "j1").TargetUserId);
        var bob = suggestion.Users.Single(u => u.SourceUserId == "j2");
        Assert.Equal(AdoptionUserAction.Create, bob.Action);
        Assert.Equal("Bob", bob.NewAccountName);
    }

    [Fact]
    public void Suggester_OmitsIdentityPairs()
    {
        var capture = Capture(("j1", "film", "/media/films/a.mkv"));
        capture.Libraries.Add(new AdoptionSourceLibraryDto { Name = "Films", Locations = ["/media/films"] });

        var suggestion = AdoptionMappingSuggester.Suggest(capture, [Target(_film, "/media/films/a.mkv")], []);

        Assert.Empty(suggestion.Paths);
    }

    private static AdoptionPlan Build(
        JellyfinCapture capture,
        IReadOnlyList<TargetItem> targets,
        Dictionary<string, AdoptionUserMappingDto> users,
        IReadOnlyList<AdoptionPathMappingDto> paths,
        params (Guid User, Guid Item, AdoptionUserStateDto State)[] existing)
    {
        var states = new RecordingStates();
        foreach (var (user, item, state) in existing)
        {
            states.Rows[(user, item)] = state;
        }

        return AdoptionPlanner.Build(capture, targets, new ValidatedMapping(users, AdoptionPaths.ValidatePrefixes(paths)), states);
    }

    private static Dictionary<string, AdoptionUserMappingDto> Map(params (string Source, Guid Target)[] pairs)
        => pairs.ToDictionary(p => p.Source, p => new AdoptionUserMappingDto { SourceUserId = p.Source, Action = AdoptionUserAction.Map, TargetUserId = p.Target });

    private static List<AdoptionPathMappingDto> Paths(params (string Source, string Target)[] pairs)
        => pairs.Select(p => new AdoptionPathMappingDto { Source = p.Source, Target = p.Target }).ToList();

    private static JellyfinCapture Capture((string User, string Item, string Path) first, params CapturedState[] states)
        => new()
        {
            ServerId = "s",
            Version = "12.4.0",
            Users = [new CapturedUser(first.User, "alice")],
            Items = [Item(first.Item, first.Path)],
            States = new() { [first.User] = [.. states] }
        };

    private static CapturedItem Item(string id, string path)
        => new(id, "Movie", id, path, new Dictionary<string, string>(), 70 * Minute);

    private static TargetItem Target(Guid id, string path)
        => new(id, "Movie", path, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase), 70 * Minute);

#pragma warning disable IDE0060 // The user parameter documents which account the state belongs to.
    private static CapturedState State(string user, string item, bool played = false, bool favorite = false, long position = 0, DateTime? lastPlayed = null)
        => new(item, new AdoptionUserStateDto { Played = played, PlayCount = played ? 1 : 0, IsFavorite = favorite, PlaybackPositionTicks = position, LastPlayedDate = lastPlayed });
#pragma warning restore IDE0060

    private sealed class RecordingStates : ITargetStateSource
    {
        public Dictionary<(Guid User, Guid Item), AdoptionUserStateDto> Rows { get; } = [];

        public List<Guid> Calls { get; } = [];

        public IReadOnlyDictionary<Guid, AdoptionUserStateDto> GetStates(Guid userId, IReadOnlyCollection<Guid> itemIds)
        {
            Calls.Add(userId);
            return itemIds
                .Where(i => Rows.ContainsKey((userId, i)))
                .ToDictionary(i => i, i => Rows[(userId, i)]);
        }
    }
}
