using System;

namespace Tesserafin.Providers.Plugins.TvMaze;

internal sealed record TvMazeShow(int Id, string? Name, DateOnly? Premiered, TvMazeExternalIds? Externals, TvMazeImage? Image);
