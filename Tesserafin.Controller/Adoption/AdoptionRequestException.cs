using System;

namespace Tesserafin.Controller.Adoption;

/// <summary>
/// A Jellyfin import request was refused. <see cref="Code"/> is a fixed, data-free reason.
/// </summary>
public sealed class AdoptionRequestException : Exception
{
    /// <summary>
    /// Initializes a new instance of the <see cref="AdoptionRequestException"/> class.
    /// </summary>
    public AdoptionRequestException()
        : this("invalid-request")
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="AdoptionRequestException"/> class.
    /// </summary>
    /// <param name="code">The fixed reason code.</param>
    public AdoptionRequestException(string code)
        : base(code)
    {
        Code = code;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="AdoptionRequestException"/> class.
    /// </summary>
    /// <param name="code">The fixed reason code.</param>
    /// <param name="innerException">The inner exception.</param>
    public AdoptionRequestException(string code, Exception innerException)
        : base(code, innerException)
    {
        Code = code;
    }

    /// <summary>
    /// Gets the fixed reason code, such as <c>mapping-user-duplicate-target</c>.
    /// </summary>
    public string Code { get; }

    /// <summary>
    /// Gets a value indicating whether the refusal is a state conflict rather than bad input.
    /// </summary>
    public bool IsConflict { get; init; }
}
