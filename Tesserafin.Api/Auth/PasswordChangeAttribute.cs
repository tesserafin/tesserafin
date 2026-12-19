using System;

namespace Tesserafin.Api.Auth;

/// <summary>
/// Marks the only endpoint available to sessions with a temporary password.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class PasswordChangeAttribute : Attribute
{
}
