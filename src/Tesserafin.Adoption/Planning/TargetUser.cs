using System;

namespace Tesserafin.Adoption.Planning;

/// <summary>
/// A Tesserafin account, as the planner sees it.
/// </summary>
/// <param name="Id">The user id.</param>
/// <param name="Name">The user name.</param>
internal sealed record TargetUser(Guid Id, string Name);
