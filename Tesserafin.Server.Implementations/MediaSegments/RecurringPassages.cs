using System;
using System.Collections.Generic;
using System.Numerics;

namespace Tesserafin.Server.Implementations.MediaSegments;

/// <summary>
/// Finds the passages of a sound that other sounds hold too, wherever they are in them.
/// </summary>
public static class RecurringPassages
{
    /// <summary>The other sounds that have to hold a passage.</summary>
    public const int Peers = 2;

    /// <summary>The same sound differs by less than this many bits in a word, on average; two sounds by 16.</summary>
    private const int SameBits = 10;

    /// <summary>The words that this average is over: one second.</summary>
    private const int Smoothing = AudioFingerprint.WordsPerSecond;

    /// <summary>
    /// The shortest piece of a passage: five seconds. Two copies of a tape or a film do not run at the same speed,
    /// so one passage comes in pieces, each at another distance.
    /// </summary>
    private const int Piece = 5 * AudioFingerprint.WordsPerSecond;

    /// <summary>The words that may be missing between two pieces: five seconds, for a title or a name that changes.</summary>
    private const int Gap = 5 * AudioFingerprint.WordsPerSecond;

    /// <summary>
    /// Finds the passages.
    /// </summary>
    /// <param name="sound">The fingerprint to look in.</param>
    /// <param name="others">The fingerprints of the other sounds.</param>
    /// <param name="shortest">The shortest passage that counts, in words.</param>
    /// <returns>The first word of each passage and the one after its last.</returns>
    public static IReadOnlyList<(int Start, int End)> Find(uint[] sound, IEnumerable<uint[]> others, int shortest)
    {
        var votes = new int[sound.Length];
        foreach (var other in others)
        {
            var held = new bool[sound.Length];
            for (var shift = Piece - sound.Length; shift <= other.Length - Piece; shift++)
            {
                Mark(sound, other, shift, held);
            }

            for (var i = 0; i < held.Length; i++)
            {
                votes[i] += held[i] ? 1 : 0;
            }
        }

        var passages = new List<(int Start, int End)>();
        foreach (var run in Runs(votes.Length, i => votes[i] >= Peers))
        {
            if (passages.Count > 0 && run.Start - passages[^1].End <= Gap)
            {
                passages[^1] = (passages[^1].Start, run.End);
            }
            else
            {
                passages.Add(run);
            }
        }

        return passages.FindAll(passage => passage.End - passage.Start >= shortest);
    }

    /// <summary>Marks what both hold when word <c>i</c> of one is word <c>i + shift</c> of the other.</summary>
    private static void Mark(uint[] sound, uint[] other, int shift, bool[] held)
    {
        var first = Math.Max(0, -shift);
        var count = Math.Min(sound.Length - first, other.Length - first - shift);
        var left = sound.AsSpan(first, count);
        var right = other.AsSpan(first + shift, count);

        var total = 0;
        var start = -1;
        for (var i = 0; i < count; i++)
        {
            total += BitOperations.PopCount(left[i] ^ right[i]);
            if (i >= Smoothing)
            {
                total -= BitOperations.PopCount(left[i - Smoothing] ^ right[i - Smoothing]);
            }

            if (i < Smoothing - 1)
            {
                continue;
            }

            // The average is about the middle of its words.
            var middle = i - (Smoothing / 2);
            var same = total <= SameBits * Smoothing;
            if (same && start < 0)
            {
                start = middle;
            }

            if (start >= 0 && (!same || i == count - 1))
            {
                Keep(left, start, same ? count : middle, first);
                start = -1;
            }
        }

        void Keep(ReadOnlySpan<uint> words, int from, int to, int offset)
        {
            if (to - from < Piece)
            {
                return;
            }

            // Silence and a steady tone are like themselves everywhere.
            var different = new HashSet<uint>();
            foreach (var word in words[from..to])
            {
                different.Add(word);
            }

            if (different.Count >= (to - from) / 2)
            {
                held.AsSpan(offset + from, to - from).Fill(true);
            }
        }
    }

    private static IEnumerable<(int Start, int End)> Runs(int length, Func<int, bool> holds)
    {
        var start = -1;
        for (var i = 0; i <= length; i++)
        {
            var on = i < length && holds(i);
            if (on && start < 0)
            {
                start = i;
            }
            else if (!on && start >= 0)
            {
                yield return (start, i);
                start = -1;
            }
        }
    }
}
