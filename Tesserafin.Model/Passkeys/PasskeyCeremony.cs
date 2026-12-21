using System;
using System.Text.Json;

namespace Tesserafin.Model.Passkeys;

/// <summary>The start of a WebAuthn ceremony: options to hand to the browser, and the id to answer with.</summary>
/// <param name="CeremonyId">Single-use id of this ceremony, valid five minutes.</param>
/// <param name="Options">
/// The WebAuthn options JSON, as <c>PublicKeyCredential.parseCreationOptionsFromJSON</c>
/// (or <c>parseRequestOptionsFromJSON</c>) reads it.
/// </param>
public sealed record PasskeyCeremony(Guid CeremonyId, JsonElement Options);
