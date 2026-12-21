using System;

namespace Tesserafin.Controller.Passkeys;

/// <summary>A verified passkey assertion: who it proves, and with which passkey.</summary>
/// <param name="UserId">The person.</param>
/// <param name="PasskeyId">The passkey used.</param>
/// <param name="PasskeyName">Its name, for the logs.</param>
public sealed record PasskeySignIn(Guid UserId, Guid PasskeyId, string PasskeyName);
