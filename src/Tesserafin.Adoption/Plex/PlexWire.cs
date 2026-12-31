namespace Tesserafin.Adoption.Plex;

/// <summary>
/// The subset of Plex responses the importer reads. Unknown fields are ignored.
/// </summary>
internal static class PlexWire
{
    /// <summary>
    /// The envelope of every Plex answer.
    /// </summary>
    internal sealed class Answer
    {
        public Container? MediaContainer { get; set; }
    }

    /// <summary>
    /// <c>GET /identity</c> and <c>GET /</c>.
    /// </summary>
    internal sealed class Container
    {
        public string? MachineIdentifier { get; set; }

        public string? Version { get; set; }

        public string? FriendlyName { get; set; }
    }
}
