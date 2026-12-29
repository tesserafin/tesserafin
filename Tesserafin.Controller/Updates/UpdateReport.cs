namespace Tesserafin.Controller.Updates;

/// <summary>
/// Whether a newer version of the server has been published.
/// </summary>
/// <param name="State">What is known.</param>
/// <param name="Version">The newer version, when there is one.</param>
/// <param name="NotesUrl">The page that says what this version changes.</param>
public sealed record UpdateReport(UpdateState State, string? Version = null, string? NotesUrl = null);
