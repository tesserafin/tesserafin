using System;
using System.Collections.Generic;
using System.Linq;

namespace Tesserafin.Api.Models.PlaybackSessionDtos;

/// <summary>
/// Validates the <c>PlaybackAttemptId</c>, which a client gives to every request of one playback attempt,
/// retries included, so that their log lines can be joined.
/// </summary>
/// <remarks>
/// The value is the client's: any text, as long as it can be written to a log. Nothing is read out of it and
/// no access depends on it.
/// </remarks>
public static class PlaybackAttemptIdValidator
{
    /// <summary>
    /// The maximum accepted length, in characters. Two GUIDs take 73.
    /// </summary>
    public const int MaxLength = 128;

    /// <summary>
    /// The name of the attempt id in the log, whichever endpoint writes the line.
    /// </summary>
    public const string LogPropertyName = "PlaybackAttemptId";

    /// <summary>
    /// Validates an attempt id, and adds a message to <paramref name="errors"/> for each violation.
    /// </summary>
    /// <remarks>
    /// The field is optional, but a blank one is refused: it would join every attempt that also sent a blank.
    /// </remarks>
    /// <param name="value">The value, or <see langword="null"/> when the client left it out.</param>
    /// <param name="errors">The errors to add to.</param>
    public static void Validate(string? value, ICollection<string> errors)
    {
        ArgumentNullException.ThrowIfNull(errors);

        if (value is null)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(value))
        {
            errors.Add("playbackAttemptId must not be empty or whitespace when supplied - omit the field entirely instead.");
            return;
        }

        if (value.Length > MaxLength)
        {
            errors.Add($"playbackAttemptId must be at most {MaxLength} characters when supplied (got {value.Length}).");
        }

        if (value.Any(char.IsControl))
        {
            errors.Add("playbackAttemptId must not contain control characters when supplied.");
        }
    }
}
