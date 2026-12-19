using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Tesserafin.Adoption.Jellyfin;
using Tesserafin.Controller.Adoption;
using Tesserafin.Model.Adoption;

namespace Tesserafin.Adoption.Planning;

/// <summary>
/// Checks a mapping against the capture and the current Tesserafin accounts.
/// </summary>
/// <remarks>
/// Every Jellyfin account must appear exactly once. Two Jellyfin accounts can never land in one
/// Tesserafin account. A new account name must be valid and free, among existing accounts and
/// among the other accounts to create. Matching names are never enough on their own: a mapping is
/// only what the administrator sent.
/// </remarks>
internal static partial class AdoptionMappingValidator
{
    /// <summary>
    /// The longest new account name accepted.
    /// </summary>
    public const int MaxNameLength = 64;

    /// <summary>
    /// Validates a mapping.
    /// </summary>
    /// <param name="mapping">The mapping.</param>
    /// <param name="capture">The capture.</param>
    /// <param name="targetUsers">The current Tesserafin accounts.</param>
    /// <returns>The validated mapping.</returns>
    /// <exception cref="AdoptionRequestException">The mapping is refused; the code names the rule.</exception>
    public static ValidatedMapping Validate(AdoptionMappingDto mapping, JellyfinCapture capture, IReadOnlyList<TargetUser> targetUsers)
    {
        var sourceIds = capture.Users.Select(u => u.Id).ToHashSet(StringComparer.Ordinal);
        var targetIds = targetUsers.Select(u => u.Id).ToHashSet();
        var existingNames = targetUsers.Select(u => u.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var users = new Dictionary<string, AdoptionUserMappingDto>(StringComparer.Ordinal);
        var usedTargets = new HashSet<Guid>();
        var newNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in mapping.Users ?? [])
        {
            if (entry is null || !sourceIds.Contains(entry.SourceUserId) || !users.TryAdd(entry.SourceUserId, entry))
            {
                throw new AdoptionRequestException("mapping-user-unknown-or-repeated");
            }

            switch (entry.Action)
            {
                case AdoptionUserAction.Map:
                    if (entry.TargetUserId is not { } target || !targetIds.Contains(target) || entry.NewAccountName is not null)
                    {
                        throw new AdoptionRequestException("mapping-user-target-invalid");
                    }

                    if (!usedTargets.Add(target))
                    {
                        throw new AdoptionRequestException("mapping-user-duplicate-target");
                    }

                    break;
                case AdoptionUserAction.Create:
                    var name = entry.NewAccountName;
                    if (entry.TargetUserId is not null || !IsValidName(name))
                    {
                        throw new AdoptionRequestException("mapping-user-name-invalid");
                    }

                    if (existingNames.Contains(name!) || !newNames.Add(name!))
                    {
                        throw new AdoptionRequestException("mapping-user-name-taken");
                    }

                    break;
                case AdoptionUserAction.Skip:
                    if (entry.TargetUserId is not null || entry.NewAccountName is not null)
                    {
                        throw new AdoptionRequestException("mapping-user-skip-invalid");
                    }

                    break;
                default:
                    throw new AdoptionRequestException("mapping-user-action-invalid");
            }
        }

        if (users.Count != sourceIds.Count)
        {
            throw new AdoptionRequestException("mapping-user-missing");
        }

        return new ValidatedMapping(users, AdoptionPaths.ValidatePrefixes(mapping.Paths ?? []));
    }

    /// <summary>
    /// Returns whether a name is a valid Tesserafin user name. Same rule as <c>UserManager</c>.
    /// </summary>
    /// <param name="name">The name.</param>
    /// <returns><c>true</c> when valid.</returns>
    public static bool IsValidName(string? name)
        => !string.IsNullOrWhiteSpace(name) && name.Length <= MaxNameLength && ValidUsernameRegex().IsMatch(name);

    // Kept identical to UserManager.ValidUsernameRegex; CreateUserAsync re-checks at apply time.
    [GeneratedRegex(@"^(?!\s)[\w\ \-'._@+]+(?<!\s)$")]
    private static partial Regex ValidUsernameRegex();
}
