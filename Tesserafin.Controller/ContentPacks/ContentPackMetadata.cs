using Tesserafin.Data.Enums;

namespace Tesserafin.Controller.ContentPacks;

/// <summary>
/// What a person decides about a content pack.
/// </summary>
/// <param name="Name">The name. Trimmed; it must not be empty.</param>
/// <param name="Description">The optional description.</param>
/// <param name="Media">What the pack is for.</param>
/// <param name="FillsItself">Whether the pack holds everything of its <paramref name="Media"/>, besides what is put in it.</param>
public sealed record ContentPackMetadata(string Name, string? Description = null, ContentPackMedia Media = ContentPackMedia.Any, bool FillsItself = false);
