namespace Tesserafin.Adoption.Jellyfin;

/// <summary>
/// A captured Jellyfin account.
/// </summary>
/// <param name="Id">The Jellyfin user id.</param>
/// <param name="Name">The user name.</param>
internal sealed record CapturedUser(string Id, string Name);
