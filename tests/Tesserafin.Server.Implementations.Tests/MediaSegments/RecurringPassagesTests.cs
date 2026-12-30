using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using Tesserafin.Server.Implementations.MediaSegments;
using Xunit;

namespace Tesserafin.Server.Implementations.Tests.MediaSegments;

public class RecurringPassagesTests
{
    private const int Shortest = 15 * AudioFingerprint.WordsPerSecond;

    [Fact]
    public void Find_SameSoundAtOtherPlacesAndVolumes_GivesItsBoundaries()
    {
        // The third has its intro after a story of its own, and is quieter.
        var episodes = new[]
        {
            Sound((1, 0.0), (100, 40), (2, 60)),
            Sound((3, 12.34), (100, 40), (4, 60)),
            Sound(0.2, (5, 70.07), (100, 40), (6, 30)),
        };

        AssertIntro(Find(episodes, 0), 0, 40);
        AssertIntro(Find(episodes, 1), 12.34, 52.34);
        AssertIntro(Find(episodes, 2), 70.07, 110.07);
    }

    [Fact]
    public void Find_AnotherIntroFromTheNextSeason_GivesEachItsOwn()
    {
        var episodes = Enumerable.Range(1, 6)
            .Select(episode => Sound((episode, 10), (episode <= 3 ? 100 : 200, 30), (10 + episode, 40)))
            .ToArray();

        for (var episode = 0; episode < episodes.Length; episode++)
        {
            AssertIntro(Find(episodes, episode), 10, 40);
        }
    }

    [Fact]
    public void Find_AnIntroOfItsOwn_GivesNothing()
    {
        var episodes = new[]
        {
            Sound((1, 5), (100, 30), (2, 40)),
            Sound((3, 5), (100, 30), (4, 40)),
            Sound((5, 5), (100, 30), (6, 40)),
            Sound((7, 5), (666, 30), (8, 40)),
        };

        Assert.Empty(Find(episodes, 3));
        AssertIntro(Find(episodes, 0), 5, 35);
    }

    [Fact]
    public void Find_OnlyOneOtherHasIt_GivesNothing()
    {
        var episodes = new[]
        {
            Sound((1, 5), (100, 30), (2, 40)),
            Sound((3, 5), (100, 30), (4, 40)),
            Sound((5, 75)),
        };

        Assert.Empty(Find(episodes, 0));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(100)]
    public void Find_SilenceOrAShortTitle_GivesNothing(int seed)
    {
        var length = seed == 0 ? 40 : 8;
        var episodes = new[]
        {
            Sound((1, 5), (seed, length), (2, 40)),
            Sound((3, 9), (seed, length), (4, 40)),
            Sound((5, 7), (seed, length), (6, 40)),
        };

        Assert.Empty(Find(episodes, 0));
    }

    [Fact]
    public void Find_TwoPassages_GivesBoth()
    {
        var episodes = new[]
        {
            Sound((1, 5), (100, 20), (2, 30), (200, 25), (3, 30)),
            Sound((4, 9), (100, 20), (5, 12), (200, 25), (6, 30)),
            Sound((7, 1), (100, 20), (8, 44), (200, 25), (9, 30)),
        };

        Assert.Equal(2, Find(episodes, 0).Count);
    }

    [Fact]
    public void Compute_LessThanAWord_GivesNothing()
    {
        Assert.Empty(AudioFingerprint.Compute([]));
        Assert.Empty(AudioFingerprint.Compute(new byte[8192]));
        Assert.Empty(RecurringPassages.Find([], [[], [1, 2, 3]], Shortest));
    }

    private static IReadOnlyList<(int Start, int End)> Find(uint[][] episodes, int episode)
        => RecurringPassages.Find(episodes[episode], episodes.Where((_, other) => other != episode), Shortest);

    private static void AssertIntro(IReadOnlyList<(int Start, int End)> passages, double start, double end)
    {
        var passage = Assert.Single(passages);
        Assert.InRange(AudioFingerprint.TimeOf(passage.Start).TotalSeconds, start - 0.75, start + 1);
        Assert.InRange(AudioFingerprint.TimeOf(passage.End).TotalSeconds, end - 0.75, end + 0.75);
    }

    private static uint[] Sound(params (int Seed, double Seconds)[] parts) => Sound(0.5, parts);

    /// <summary>Noise that is the same for the same seed, silence for 0, under a hiss that is always another.</summary>
    private static uint[] Sound(double volume, params (int Seed, double Seconds)[] parts)
    {
        var hiss = new Random(parts[0].Seed * 7919);
        var samples = parts.SelectMany(part =>
        {
            var noise = new Random(part.Seed);
            return Enumerable.Range(0, (int)(part.Seconds * AudioFingerprint.SampleRate))
                .Select(_ => part.Seed == 0 ? 0 : (volume * ((noise.NextDouble() * 2) - 1)) + (0.02 * hiss.NextDouble()));
        });

        var pcm = new List<byte>();
        Span<byte> bytes = stackalloc byte[2];
        foreach (var sample in samples)
        {
            BinaryPrimitives.WriteInt16LittleEndian(bytes, (short)(sample * short.MaxValue));
            pcm.AddRange(bytes);
        }

        return AudioFingerprint.Compute(pcm.ToArray());
    }
}
