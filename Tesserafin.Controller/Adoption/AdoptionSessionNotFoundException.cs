using System;

namespace Tesserafin.Controller.Adoption;

/// <summary>
/// The Jellyfin import session does not exist.
/// </summary>
public sealed class AdoptionSessionNotFoundException : Exception
{
    /// <summary>
    /// Initializes a new instance of the <see cref="AdoptionSessionNotFoundException"/> class.
    /// </summary>
    public AdoptionSessionNotFoundException()
        : base("The import session does not exist.")
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="AdoptionSessionNotFoundException"/> class.
    /// </summary>
    /// <param name="message">The message.</param>
    public AdoptionSessionNotFoundException(string message)
        : base(message)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="AdoptionSessionNotFoundException"/> class.
    /// </summary>
    /// <param name="message">The message.</param>
    /// <param name="innerException">The inner exception.</param>
    public AdoptionSessionNotFoundException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
