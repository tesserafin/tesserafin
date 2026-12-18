using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Tesserafin.Adoption.Jellyfin;
using Tesserafin.Adoption.Planning;
using Tesserafin.Model.Adoption;
using Xunit;

namespace Tesserafin.Adoption.Tests;

/// <summary>
/// Capture and plan against a real, disposable Jellyfin container seeded by
/// <c>ci/adoption/rehearse-jellyfin-capture.sh</c>. Skipped unless that script runs it.
/// </summary>
/// <remarks>
/// The fixture: two accounts (the admin and a member), libraries <c>/srv/films</c> (A, B) and
/// <c>/srv/archive</c> (a second copy of A). The admin has A watched and B favourite; the member
/// has A resumable at 20 s.
/// </remarks>
[Trait("Category", "JellyfinRehearsal")]
public sealed class JellyfinRehearsalTests
{
    private const long Twenty = 20 * TimeSpan.TicksPerSecond;

    private static readonly Guid _adminTarget = Guid.Parse("aaaaaaaa-0000-0000-0000-00000000000a");
    private static readonly Guid _memberTarget = Guid.Parse("bbbbbbbb-0000-0000-0000-00000000000b");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RealJellyfin_CapturesTheSeededState_AndPlansIt()
    {
        var (url, key, version, adminId, memberId) = Environment();
        using var client = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, UseProxy = false }) { Timeout = TimeSpan.FromSeconds(30) };
        var reader = new JellyfinSourceReader(client, JellyfinEndpointPolicy.ParseServerUrl(url), key);

        var capture = await JellyfinCapturer.CaptureAsync(reader, Ct);

        Assert.StartsWith(version, capture.Version, StringComparison.Ordinal);
        Assert.Equal(2, capture.Users.Count);
        Assert.Contains(capture.Users, u => u.Id == adminId);
        Assert.Contains(capture.Users, u => u.Id == memberId);
        Assert.Equal(3, capture.Items.Count);
        Assert.All(capture.Items, i => Assert.True(i.RunTimeTicks > Twenty, "runtime probed"));
        var a = capture.Items.Single(i => i.Path == "/srv/films/A (2020)/A (2020).mp4");
        var b = capture.Items.Single(i => i.Path == "/srv/films/B (2021)/B (2021).mp4");
        Assert.Single(capture.Items, i => i.Path == "/srv/archive/A (2020)/A (2020).mp4");

        var admin = capture.States[adminId].ToDictionary(s => s.ItemId, s => s.State);
        Assert.Equal(2, admin.Count);
        Assert.True(admin[a.Id].Played);
        Assert.True(admin[a.Id].PlayCount >= 1);
        Assert.NotNull(admin[a.Id].LastPlayedDate);
        Assert.True(admin[b.Id].IsFavorite);
        var member = Assert.Single(capture.States[memberId]);
        Assert.Equal(a.Id, member.ItemId);
        Assert.Equal(Twenty, member.State.PlaybackPositionTicks);

        // Plan against a target that holds the same files under /library/films.
        var targets = new List<TargetItem>
        {
            new(Guid.NewGuid(), "Movie", "/library/films/A (2020)/A (2020).mp4", new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase), a.RunTimeTicks),
            new(Guid.NewGuid(), "Movie", "/library/films/B (2021)/B (2021).mp4", new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase), b.RunTimeTicks)
        };
        var users = new Dictionary<string, AdoptionUserMappingDto>
        {
            [adminId] = new() { SourceUserId = adminId, Action = AdoptionUserAction.Map, TargetUserId = _adminTarget },
            [memberId] = new() { SourceUserId = memberId, Action = AdoptionUserAction.Create, NewAccountName = "Rehearsal member" }
        };

        var plan = AdoptionPlanner.Build(capture, targets, new ValidatedMapping(users, Prefixes(("/srv/films", "/library/films"))), new EmptyTarget());
        Assert.Equal(3, plan.Records.Count);
        Assert.All(plan.Records, r => Assert.Equal(AdoptionRecordStatus.Import, r.Status));

        // Mapping the archive onto the same folder makes A ambiguous for both accounts; B stays.
        var ambiguous = AdoptionPlanner.Build(
            capture,
            targets,
            new ValidatedMapping(users, Prefixes(("/srv/films", "/library/films"), ("/srv/archive", "/library/films"))),
            new EmptyTarget());
        Assert.Equal(2, ambiguous.Records.Count(r => r.Status == AdoptionRecordStatus.AmbiguousSourcePath));
        Assert.Equal(AdoptionRecordStatus.Import, ambiguous.Records.Single(r => r.SourceItemId == b.Id).Status);

        // The suggester finds the folder pair from the files alone.
        var suggested = AdoptionMappingSuggester.SuggestPaths(capture, targets);
        Assert.Contains(suggested, p => p.Source == "/srv/films" && p.Target == "/library/films");
    }

    [Fact]
    public async Task RealJellyfin_RefusesAWrongKey()
    {
        var (url, _, _, _, _) = Environment();
        using var client = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, UseProxy = false });
        var reader = new JellyfinSourceReader(client, JellyfinEndpointPolicy.ParseServerUrl(url), "not-a-jellyfin-key");

        var ex = await Assert.ThrowsAsync<JellyfinCaptureException>(() => JellyfinCapturer.CaptureAsync(reader, Ct));
        Assert.Equal(AdoptionFailureReason.Unauthorized, ex.Reason);
    }

    private static (string Url, string Key, string Version, string AdminId, string MemberId) Environment()
    {
        var url = System.Environment.GetEnvironmentVariable("ADOPTION_REHEARSAL_URL");
        var keyFile = System.Environment.GetEnvironmentVariable("ADOPTION_REHEARSAL_KEY_FILE");
        if (string.IsNullOrEmpty(url) || string.IsNullOrEmpty(keyFile))
        {
            Assert.Skip("Run by ci/adoption/rehearse-jellyfin-capture.sh only.");
        }

        return (
            url,
            File.ReadAllText(keyFile).Trim(),
            System.Environment.GetEnvironmentVariable("ADOPTION_REHEARSAL_VERSION")!,
            System.Environment.GetEnvironmentVariable("ADOPTION_REHEARSAL_ADMIN_ID")!,
            System.Environment.GetEnvironmentVariable("ADOPTION_REHEARSAL_MEMBER_ID")!);
    }

    private static IReadOnlyList<(string Source, string Target)> Prefixes(params (string Source, string Target)[] pairs)
        => AdoptionPaths.ValidatePrefixes(pairs.Select(p => new AdoptionPathMappingDto { Source = p.Source, Target = p.Target }).ToList());

    private sealed class EmptyTarget : ITargetStateSource
    {
        public IReadOnlyDictionary<Guid, AdoptionUserStateDto> GetStates(Guid userId, IReadOnlyCollection<Guid> itemIds)
            => new Dictionary<Guid, AdoptionUserStateDto>();
    }
}
