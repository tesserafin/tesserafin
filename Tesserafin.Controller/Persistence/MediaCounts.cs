namespace Tesserafin.Controller.Persistence;

/// <summary>
/// The media in a folder, as one user knows them.
/// </summary>
/// <param name="Played">How many the user played.</param>
/// <param name="Total">How many the user may see.</param>
/// <param name="InProgress">How many the user left in the middle, also of those that the user had played before.</param>
public readonly record struct MediaCounts(int Played, int Total, int InProgress);
