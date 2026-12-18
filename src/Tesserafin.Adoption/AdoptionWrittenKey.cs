namespace Tesserafin.Adoption;

/// <summary>
/// A user data row an imported record wrote, and whether it existed before.
/// </summary>
/// <param name="Key">The user data key.</param>
/// <param name="Existed">Whether the row existed before the write.</param>
internal sealed record AdoptionWrittenKey(string Key, bool Existed);
