using Tesserafin.Model.Session.PlayOn;

namespace Tesserafin.Controller.Session.PlayOn;

/// <summary>
/// The outcome of a Play on request and, unless refused or unknown, the receiver state after it.
/// </summary>
/// <param name="Outcome">The outcome.</param>
/// <param name="Receiver">The receiver state, or <c>null</c> when the outcome is <see cref="PlayOnOutcome.Refused"/> or <see cref="PlayOnOutcome.Unknown"/>.</param>
public sealed record PlayOnResult(PlayOnOutcome Outcome, PlayOnReceiverDto? Receiver);
