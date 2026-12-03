using System;

namespace Tesserafin.Providers.Plugins.TvMaze;

internal sealed record TvMazeEpisode(int Id, string? Name, string? Type, int Season, int? Number, DateOnly? Airdate);
