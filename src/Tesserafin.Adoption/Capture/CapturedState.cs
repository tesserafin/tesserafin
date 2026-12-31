using Tesserafin.Model.Adoption;

namespace Tesserafin.Adoption.Capture;

/// <summary>
/// One account's state for one item.
/// </summary>
/// <param name="ItemId">The source item id.</param>
/// <param name="State">The state.</param>
internal sealed record CapturedState(string ItemId, AdoptionUserStateDto State);
