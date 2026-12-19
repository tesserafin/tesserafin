using System.Collections.Generic;
using Tesserafin.Model.Adoption;

namespace Tesserafin.Adoption.Planning;

/// <summary>
/// A mapping that passed <see cref="AdoptionMappingValidator"/>.
/// </summary>
/// <param name="Users">One entry per Jellyfin account id.</param>
/// <param name="Paths">The folder prefixes, longest source first.</param>
internal sealed record ValidatedMapping(
    IReadOnlyDictionary<string, AdoptionUserMappingDto> Users,
    IReadOnlyList<(string Source, string Target)> Paths);
