using System.Collections.Generic;
using Tesserafin.Model.Session.PlayOn;

namespace Tesserafin.Controller.Session.PlayOn;

/// <summary>
/// Registers Play on receivers and admits controller commands against them (RFC-0009 §§3, 5.3, 5.4).
/// </summary>
public interface IPlayOnReceiverRegistry
{
    /// <summary>
    /// Registers the calling session as a receiver. A previous registration of the same session is superseded,
    /// and its reference becomes unknown.
    /// </summary>
    /// <param name="receiver">The authenticated receiver session.</param>
    /// <returns>The new registration, or <c>null</c> when the session cannot be controlled.</returns>
    PlayOnReceiverDto? Register(SessionInfo receiver);

    /// <summary>
    /// Lists the receivers the controller may control.
    /// </summary>
    /// <param name="controller">The authenticated controller session.</param>
    /// <returns>The receivers.</returns>
    IReadOnlyList<PlayOnReceiverDto> GetReceivers(SessionInfo controller);

    /// <summary>
    /// Reads one receiver's current state.
    /// </summary>
    /// <param name="controller">The authenticated controller session.</param>
    /// <param name="reference">The receiver reference.</param>
    /// <returns>The result.</returns>
    PlayOnResult GetReceiver(SessionInfo controller, string reference);

    /// <summary>
    /// Authorizes and admits a command in one atomic step.
    /// </summary>
    /// <param name="controller">The authenticated controller session.</param>
    /// <param name="reference">The receiver reference.</param>
    /// <param name="request">The command and the state the controller expects.</param>
    /// <returns>The result.</returns>
    PlayOnResult TryAdmit(SessionInfo controller, string reference, PlayOnCommandRequest request);
}
