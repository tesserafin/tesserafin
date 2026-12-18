using System;
using System.Text.Json.Serialization;

namespace Tesserafin.Model.Adoption;

/// <summary>
/// The five per-user fields the import moves.
/// </summary>
public sealed record AdoptionUserStateDto
{
    /// <summary>
    /// Gets a value indicating whether the item is watched.
    /// </summary>
    public bool Played { get; init; }

    /// <summary>
    /// Gets the play count.
    /// </summary>
    public int PlayCount { get; init; }

    /// <summary>
    /// Gets a value indicating whether the item is a favourite.
    /// </summary>
    public bool IsFavorite { get; init; }

    /// <summary>
    /// Gets the resume position, in ticks.
    /// </summary>
    public long PlaybackPositionTicks { get; init; }

    /// <summary>
    /// Gets the last played date, in UTC.
    /// </summary>
    public DateTime? LastPlayedDate { get; init; }

    /// <summary>
    /// Gets a value indicating whether every field holds its empty value. Not part of the contract.
    /// </summary>
    [JsonIgnore]
    public bool IsEmpty => !Played && PlayCount == 0 && !IsFavorite && PlaybackPositionTicks == 0 && LastPlayedDate is null;
}
