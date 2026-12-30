using System;

namespace Tesserafin.Networking.Https;

/// <summary>
/// The certificate authority refused a request.
/// </summary>
public sealed class AcmeException : Exception
{
    private const string TypePrefix = "urn:ietf:params:acme:error:";

    /// <summary>
    /// Initializes a new instance of the <see cref="AcmeException"/> class.
    /// </summary>
    public AcmeException()
        : this("unknown", "The certificate authority refused the request.")
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="AcmeException"/> class.
    /// </summary>
    /// <param name="message">What the authority said.</param>
    public AcmeException(string message)
        : this("unknown", message)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="AcmeException"/> class.
    /// </summary>
    /// <param name="message">What the authority said.</param>
    /// <param name="innerException">The cause.</param>
    public AcmeException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="AcmeException"/> class.
    /// </summary>
    /// <param name="type">The type of the error (RFC 8555, section 6.7).</param>
    /// <param name="detail">What the authority said.</param>
    /// <param name="retryAfter">How long the authority asks to wait.</param>
    public AcmeException(string type, string detail, TimeSpan? retryAfter = null)
        : base(detail)
    {
        ArgumentNullException.ThrowIfNull(type);

        ErrorType = type.StartsWith(TypePrefix, StringComparison.Ordinal) ? type[TypePrefix.Length..] : type;
        RetryAfter = retryAfter;
    }

    /// <summary>
    /// Gets the type of the error, without its prefix, such as <c>connection</c>, <c>dns</c> or <c>rateLimited</c>.
    /// </summary>
    public string ErrorType { get; } = "unknown";

    /// <summary>
    /// Gets how long the authority asks to wait.
    /// </summary>
    public TimeSpan? RetryAfter { get; }
}
