using System;
using Tesserafin.Model.Adoption;

namespace Tesserafin.Adoption.Capture;

/// <summary>
/// A capture stopped for a fixed reason. The message never carries source data or the key.
/// </summary>
public sealed class CaptureException : Exception
{
    /// <summary>
    /// Initializes a new instance of the <see cref="CaptureException"/> class.
    /// </summary>
    public CaptureException()
        : this(AdoptionFailureReason.InvalidResponse)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="CaptureException"/> class.
    /// </summary>
    /// <param name="reason">The reason.</param>
    public CaptureException(AdoptionFailureReason reason)
        : base("Capture refused: " + reason)
    {
        Reason = reason;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="CaptureException"/> class.
    /// </summary>
    /// <param name="message">A fixed message. It must not quote source data.</param>
    public CaptureException(string message)
        : base(message)
    {
        Reason = AdoptionFailureReason.InvalidResponse;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="CaptureException"/> class.
    /// </summary>
    /// <param name="message">A fixed message. It must not quote source data.</param>
    /// <param name="innerException">The inner exception.</param>
    public CaptureException(string message, Exception innerException)
        : base(message, innerException)
    {
        Reason = AdoptionFailureReason.InvalidResponse;
    }

    /// <summary>
    /// Gets the reason.
    /// </summary>
    public AdoptionFailureReason Reason { get; }
}
