using Tesserafin.Model.MetadataProviders;

namespace Tesserafin.Api.Models.MetadataProviderDtos;

/// <summary>
/// What a provider says of a key.
/// </summary>
/// <param name="State">The state of the key.</param>
public sealed record ProviderKeyCheckResultDto(ProviderKeyState State);
