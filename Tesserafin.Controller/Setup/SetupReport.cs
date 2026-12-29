using System.Collections.Generic;
using Tesserafin.Model.MetadataProviders;

namespace Tesserafin.Controller.Setup;

/// <summary>
/// What works and what does not on a server.
/// </summary>
/// <param name="Folders">The folders of the libraries.</param>
/// <param name="Posters">The state of the TMDb key, which gives the posters.</param>
/// <param name="VideoConversion">What converts the videos.</param>
/// <param name="Backups">Where the backups go.</param>
public sealed record SetupReport(
    IReadOnlyList<LibraryFolderReport> Folders,
    ProviderKeyState Posters,
    VideoConversionReport VideoConversion,
    BackupReport Backups);
