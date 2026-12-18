namespace Tesserafin.Model.Adoption;

/// <summary>
/// What happens to one Jellyfin account.
/// </summary>
public enum AdoptionUserAction
{
    /// <summary>
    /// Import into an existing Tesserafin account.
    /// </summary>
    Map = 0,

    /// <summary>
    /// Import into a new Tesserafin account, created at apply time.
    /// </summary>
    Create = 1,

    /// <summary>
    /// Do not import this account.
    /// </summary>
    Skip = 2
}
