namespace Tesserafin.Controller.Setup;

/// <summary>
/// A folder of a library.
/// </summary>
/// <param name="Library">The name of the library.</param>
/// <param name="Path">The path of the folder.</param>
/// <param name="State">What the server can do with it.</param>
public sealed record LibraryFolderReport(string Library, string Path, LibraryFolderState State);
