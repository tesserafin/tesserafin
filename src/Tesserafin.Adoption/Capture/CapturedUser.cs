namespace Tesserafin.Adoption.Capture;

/// <summary>
/// A captured source account.
/// </summary>
/// <param name="Id">The source user id.</param>
/// <param name="Name">The user name.</param>
internal sealed record CapturedUser(string Id, string Name);
