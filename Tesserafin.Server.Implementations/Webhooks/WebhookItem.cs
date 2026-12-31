using System;

namespace Tesserafin.Server.Implementations.Webhooks;

/// <summary>
/// A film, an episode, a piece of music or anything else of the library, as other applications are told of it.
/// </summary>
/// <param name="Id">The id.</param>
/// <param name="Type">What it is.</param>
/// <param name="Name">The name.</param>
/// <param name="Year">The year.</param>
/// <param name="Series">The series of an episode.</param>
/// <param name="Season">The number of the season.</param>
/// <param name="Episode">The number of the episode.</param>
/// <param name="Album">The album of a piece of music.</param>
/// <param name="DurationSeconds">How long it lasts.</param>
internal sealed record WebhookItem(
    Guid Id,
    string Type,
    string? Name,
    int? Year,
    string? Series,
    int? Season,
    int? Episode,
    string? Album,
    long? DurationSeconds);
