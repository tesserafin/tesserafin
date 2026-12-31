using System;
using System.Collections.Generic;
using System.Linq;
using Tesserafin.Playback.Decision;

namespace Tesserafin.Api.Models.PlaybackSessionDtos;

/// <summary>
/// Validates a <see cref="PlaybackPlanRequestBase"/>'s declared <see cref="ClientCapabilities"/> and
/// <see cref="PlaybackConstraints"/> for contradictory or unusable input, before anything is planned.
/// Throws an <see cref="ArgumentException"/>, which the exception middleware answers with a 400.
/// </summary>
public static class PlaybackSessionRequestValidator
{
    /// <summary>
    /// Validates a request's capabilities and constraints, throwing <see cref="ArgumentException"/>
    /// with every violation found (not just the first) if any are invalid.
    /// </summary>
    /// <param name="request">The request to validate.</param>
    /// <exception cref="ArgumentException">The request's capabilities or constraints are invalid.</exception>
    public static void Validate(PlaybackPlanRequestBase request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var errors = new List<string>();
        ValidateCapabilities(request.Capabilities, errors);
        ValidateConstraints(request.Constraints, errors);
        PlaybackAttemptIdValidator.Validate(request.PlaybackAttemptId, errors);

        if (errors.Count > 0)
        {
            throw new ArgumentException(string.Join(" ", errors));
        }
    }

    private static void ValidateCapabilities(ClientCapabilities? capabilities, List<string> errors)
    {
        if (capabilities is null)
        {
            errors.Add("capabilities is required.");
            return;
        }

        var decode = capabilities.Decode;
        if (decode is null)
        {
            errors.Add("capabilities.decode is required.");
            return;
        }

        var directPlayProfiles = decode.DirectPlayProfiles ?? [];
        var videoCodecs = decode.VideoCodecs ?? [];
        var audioCodecs = decode.AudioCodecs ?? [];

        if (directPlayProfiles.Count == 0 && videoCodecs.Count == 0 && audioCodecs.Count == 0)
        {
            errors.Add("capabilities.decode must declare at least one direct-play profile, video codec, or audio codec - a client that can decode nothing cannot play anything.");
        }

        for (var i = 0; i < videoCodecs.Count; i++)
        {
            if (videoCodecs[i].MaxBitrate is <= 0)
            {
                errors.Add($"capabilities.decode.videoCodecs[{i}].maxBitrate must be positive if specified - a non-positive cap declares the codec supported and simultaneously unusable.");
            }
        }

        for (var i = 0; i < audioCodecs.Count; i++)
        {
            if (audioCodecs[i].MaxBitrate is <= 0)
            {
                errors.Add($"capabilities.decode.audioCodecs[{i}].maxBitrate must be positive if specified - a non-positive cap declares the codec supported and simultaneously unusable.");
            }
        }

        var duplicateVideoCodecIndex = FirstDuplicateIndex(videoCodecs.Select(c => c.Codec));
        if (duplicateVideoCodecIndex >= 0)
        {
            errors.Add($"capabilities.decode.videoCodecs declares a duplicate codec at index {duplicateVideoCodecIndex}.");
        }

        var duplicateAudioCodecIndex = FirstDuplicateIndex(audioCodecs.Select(c => c.Codec));
        if (duplicateAudioCodecIndex >= 0)
        {
            errors.Add($"capabilities.decode.audioCodecs declares a duplicate codec at index {duplicateAudioCodecIndex}.");
        }

        var outputProfiles = capabilities.OutputProfiles ?? [];
        for (var i = 0; i < outputProfiles.Count; i++)
        {
            var profile = outputProfiles[i];

            if (profile.MaxVideoBitrate is <= 0)
            {
                errors.Add($"capabilities.outputProfiles[{i}].maxVideoBitrate must be positive if specified.");
            }

            if (profile.MaxAudioBitrate is <= 0)
            {
                errors.Add($"capabilities.outputProfiles[{i}].maxAudioBitrate must be positive if specified.");
            }

            if (profile.MaxAudioChannels is <= 0)
            {
                errors.Add($"capabilities.outputProfiles[{i}].maxAudioChannels must be positive if specified.");
            }
        }
    }

    /// <summary>
    /// Returns the index of the first value that repeats an earlier one, whatever its case, or
    /// <c>-1</c> when none does. Only the index is reported: the value is text the client wrote, which
    /// belongs neither in an exception message nor in a log.
    /// </summary>
    private static int FirstDuplicateIndex(IEnumerable<string> values)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var index = 0;
        foreach (var value in values)
        {
            // The client writes the JSON, so a codec name can be null.
            if (!seen.Add(value ?? string.Empty))
            {
                return index;
            }

            index++;
        }

        return -1;
    }

    private static void ValidateConstraints(PlaybackConstraints? constraints, List<string> errors)
    {
        if (constraints is null)
        {
            errors.Add("constraints is required.");
            return;
        }

        if (constraints.MaxBitrate is <= 0)
        {
            errors.Add("constraints.maxBitrate must be positive if specified.");
        }

        if (constraints.MaxAudioChannels is <= 0)
        {
            errors.Add("constraints.maxAudioChannels must be positive if specified.");
        }

        if (constraints.ScreenSize is { Width: <= 0 } or { Height: <= 0 })
        {
            errors.Add("constraints.screenSize must be positive if specified.");
        }

        if (constraints.StartTimeTicks < 0)
        {
            errors.Add("constraints.startTimeTicks must not be negative.");
        }

        if (!constraints.AllowDirectPlay && !constraints.AllowDirectStream && !constraints.AllowTranscoding)
        {
            errors.Add("constraints must allow at least one playback method (direct play, direct stream, or transcoding) - forbidding all three leaves no viable plan.");
        }
    }
}
