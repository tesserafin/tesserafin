using System;
using System.Buffers.Binary;
using System.Numerics;

namespace Tesserafin.Server.Implementations.MediaSegments;

/// <summary>
/// What a sound is like, in 32 bits for every eighth of a second. The same recording has nearly the same bits
/// after another encoding or at another volume; two different sounds differ in half of them.
/// </summary>
/// <remarks>
/// Each bit says whether the difference between two neighbouring bands grew since two frames before
/// (J. Haitsma and T. Kalker, "A Highly Robust Audio Fingerprinting System", 2002). The frames of two episodes
/// never start at the same place in their intro. They are long, so that it costs 5 bits out of 32 at most.
/// </remarks>
public static class AudioFingerprint
{
    /// <summary>The sample rate of the sound, in Hz.</summary>
    public const int SampleRate = 5512;

    /// <summary>The words of one second.</summary>
    public const int WordsPerSecond = 8;

    private const int FrameSize = 4096;
    private const int Hop = SampleRate / WordsPerSecond;
    private const int Before = 2;
    private const int Bands = 33;
    private const double LowestHz = 300;
    private const double HighestHz = 2000;

    /// <summary>
    /// Gets the fingerprint of a sound.
    /// </summary>
    /// <param name="pcm">One channel of 16-bit little-endian samples at <see cref="SampleRate"/>.</param>
    /// <returns>The words. Word <c>n</c> is about the sound around <see cref="TimeOf"/> of <c>n</c>.</returns>
    public static uint[] Compute(ReadOnlySpan<byte> pcm)
    {
        var count = (((pcm.Length / 2) - FrameSize) / Hop) + 1 - Before;
        if (count < 1)
        {
            return [];
        }

        var window = new double[FrameSize];
        var turns = new Complex[FrameSize / 2];
        for (var i = 0; i < FrameSize; i++)
        {
            window[i] = 0.5 - (0.5 * Math.Cos(2 * Math.PI * i / FrameSize));
        }

        for (var i = 0; i < turns.Length; i++)
        {
            turns[i] = Complex.FromPolarCoordinates(1, -2 * Math.PI * i / FrameSize);
        }

        var edges = new int[Bands + 1];
        for (var i = 0; i <= Bands; i++)
        {
            edges[i] = (int)Math.Round(LowestHz * Math.Pow(HighestHz / LowestHz, (double)i / Bands) * FrameSize / SampleRate);
        }

        var words = new uint[count];
        var spectrum = new Complex[FrameSize];
        var energies = new double[Before + 1][];
        for (var i = 0; i < energies.Length; i++)
        {
            energies[i] = new double[Bands];
        }

        for (var frame = 0; frame < count + Before; frame++)
        {
            var samples = pcm.Slice(frame * Hop * 2, FrameSize * 2);
            for (var i = 0; i < FrameSize; i++)
            {
                spectrum[i] = BinaryPrimitives.ReadInt16LittleEndian(samples[(i * 2)..]) * window[i];
            }

            Transform(spectrum, turns);
            var now = energies[frame % energies.Length];
            for (var band = 0; band < Bands; band++)
            {
                now[band] = 0;
                for (var i = edges[band]; i < Math.Max(edges[band + 1], edges[band] + 1); i++)
                {
                    now[band] += (spectrum[i].Real * spectrum[i].Real) + (spectrum[i].Imaginary * spectrum[i].Imaginary);
                }
            }

            if (frame >= Before)
            {
                var before = energies[(frame - Before) % energies.Length];
                var word = 0u;
                for (var band = 0; band < Bands - 1; band++)
                {
                    word = (word << 1) | (now[band] - now[band + 1] > before[band] - before[band + 1] ? 1u : 0u);
                }

                words[frame - Before] = word;
            }
        }

        return words;
    }

    /// <summary>
    /// Gets the place in the sound that a word is about: the middle of its two frames.
    /// </summary>
    /// <param name="word">The index of the word.</param>
    /// <returns>The time since the beginning.</returns>
    public static TimeSpan TimeOf(int word)
        => TimeSpan.FromSeconds(((word * Hop) + ((FrameSize + (Before * Hop)) / 2)) / (double)SampleRate);

    /// <summary>The discrete Fourier transform, in place, for a length that is a power of two.</summary>
    private static void Transform(Complex[] values, Complex[] turns)
    {
        var bits = BitOperations.Log2((uint)values.Length);
        for (var i = 0; i < values.Length; i++)
        {
            var mirror = 0;
            for (var bit = 0; bit < bits; bit++)
            {
                mirror |= ((i >> bit) & 1) << (bits - 1 - bit);
            }

            if (mirror > i)
            {
                (values[i], values[mirror]) = (values[mirror], values[i]);
            }
        }

        for (var half = 1; half < values.Length; half *= 2)
        {
            var stride = values.Length / (2 * half);
            for (var start = 0; start < values.Length; start += 2 * half)
            {
                for (var i = 0; i < half; i++)
                {
                    var odd = values[start + i + half] * turns[i * stride];
                    values[start + i + half] = values[start + i] - odd;
                    values[start + i] += odd;
                }
            }
        }
    }
}
