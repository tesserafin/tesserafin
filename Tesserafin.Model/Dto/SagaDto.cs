using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace Tesserafin.Model.Dto;

/// <summary>
/// The saga of a film.
/// </summary>
/// <param name="Name">Its name.</param>
/// <param name="Films">The films the viewer may see, in order. The film that was asked for is one of them.</param>
public sealed record SagaDto(
    [property: Required] string Name,
    [property: Required] IReadOnlyList<BaseItemDto> Films);
