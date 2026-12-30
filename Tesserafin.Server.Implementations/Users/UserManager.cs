#pragma warning disable RS0030 // Do not use banned APIs

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using AsyncKeyedLock;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Tesserafin.Common;
using Tesserafin.Common.Extensions;
using Tesserafin.Common.Net;
using Tesserafin.Controller.Authentication;
using Tesserafin.Controller.Drawing;
using Tesserafin.Controller.Events;
using Tesserafin.Controller.Library;
using Tesserafin.Controller.Net;
using Tesserafin.Data;
using Tesserafin.Data.Entities;
using Tesserafin.Data.Enums;
using Tesserafin.Data.Events;
using Tesserafin.Data.Events.Users;
using Tesserafin.Database.Implementations;
using Tesserafin.Extensions;
using Tesserafin.Model.Configuration;
using Tesserafin.Model.Dto;
using Tesserafin.Model.Users;

namespace Tesserafin.Server.Implementations.Users
{
    /// <summary>
    /// Manages the creation and retrieval of <see cref="User"/> instances.
    /// </summary>
    public partial class UserManager : IUserManager, IDisposable
    {
        private readonly IDbContextFactory<TesserafinDbContext> _dbProvider;
        private readonly IEventManager _eventManager;
        private readonly INetworkManager _networkManager;
        private readonly IApplicationHost _appHost;
        private readonly IImageProcessor _imageProcessor;
        private readonly ILogger<UserManager> _logger;
        private readonly UserPasswords _passwords;
        private readonly PasswordResetPins _passwordResetPins;

        private readonly LockHelper _userLock = new();

        /// <summary>
        /// Initializes a new instance of the <see cref="UserManager"/> class.
        /// </summary>
        /// <param name="dbProvider">The database provider.</param>
        /// <param name="eventManager">The event manager.</param>
        /// <param name="networkManager">The network manager.</param>
        /// <param name="appHost">The application host.</param>
        /// <param name="imageProcessor">The image processor.</param>
        /// <param name="logger">The logger.</param>
        /// <param name="passwords">Checks and hashes the passwords.</param>
        /// <param name="passwordResetPins">The codes for lost passwords.</param>
        public UserManager(
            IDbContextFactory<TesserafinDbContext> dbProvider,
            IEventManager eventManager,
            INetworkManager networkManager,
            IApplicationHost appHost,
            IImageProcessor imageProcessor,
            ILogger<UserManager> logger,
            UserPasswords passwords,
            PasswordResetPins passwordResetPins)
        {
            _dbProvider = dbProvider;
            _eventManager = eventManager;
            _networkManager = networkManager;
            _appHost = appHost;
            _imageProcessor = imageProcessor;
            _logger = logger;
            _passwords = passwords;
            _passwordResetPins = passwordResetPins;
        }

        /// <inheritdoc/>
        public event EventHandler<GenericEventArgs<User>>? OnUserUpdated;

        /// <inheritdoc/>
        public IEnumerable<User> GetUsers()
        {
            using var dbContext = _dbProvider.CreateDbContext();
            return UserQuery(dbContext)
                .ToArray();
        }

        /// <inheritdoc/>
        public IEnumerable<Guid> GetUsersIds()
        {
            using var dbContext = _dbProvider.CreateDbContext();
            return dbContext.Users
                .AsNoTracking()
                .Select(user => user.Id)
                .ToArray();
        }

        // This is some regex that matches only on unicode "word" characters, as well as -, _ and @
        // In theory this will cut out most if not all 'control' characters which should help minimize any weirdness
        // Usernames can contain letters (a-z + whatever else unicode is cool with), numbers (0-9), at-signs (@), dashes (-), underscores (_), apostrophes ('), periods (.) and spaces ( )
        [GeneratedRegex(@"^(?!\s)[\w\ \-'._@+]+(?<!\s)$")]
        private static partial Regex ValidUsernameRegex();

        /// <inheritdoc/>
        public User? GetUserById(Guid id)
        {
            if (id.IsEmpty())
            {
                throw new ArgumentException("Guid can't be empty", nameof(id));
            }

            using var dbContext = _dbProvider.CreateDbContext();
            return UserQuery(dbContext)
                .FirstOrDefault(user => user.Id == id);
        }

        private static IQueryable<User> UserQuery(TesserafinDbContext dbContext)
        {
            return dbContext.Users
                            .Include(user => user.Permissions)
                            .Include(user => user.Preferences)
                            .Include(user => user.AccessSchedules)
                            .Include(user => user.ProfileImage)
                            .AsNoTracking();
        }

        /// <inheritdoc/>
        public User? GetFirstUser()
        {
            using var dbContext = _dbProvider.CreateDbContext();
            return UserQuery(dbContext).FirstOrDefault();
        }

        /// <inheritdoc/>
        public User? GetUserByName(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                throw new ArgumentException("Invalid username", nameof(name));
            }

            using var dbContext = _dbProvider.CreateDbContext();
#pragma warning disable CA1862 // Use the 'StringComparison' method overloads to perform case-insensitive string comparisons
            return UserQuery(dbContext)
                .FirstOrDefault(u => u.NormalizedUsername == name.ToUpperInvariant());
#pragma warning restore CA1862 // Use the 'StringComparison' method overloads to perform case-insensitive string comparisons
        }

        /// <inheritdoc/>
        public async Task RenameUser(Guid userId, string oldName, string newName)
        {
            ThrowIfInvalidUsername(newName);

            if (oldName.Equals(newName, StringComparison.Ordinal))
            {
                throw new ArgumentException("The new and old names must be different.");
            }

            User user = null!; // user is never actually null where its used afterwards so we can just ignore.
            using (await _userLock.LockAsync(userId).ConfigureAwait(false))
            {
                var dbContext = await _dbProvider.CreateDbContextAsync().ConfigureAwait(false);
                await using (dbContext.ConfigureAwait(false))
                {
#pragma warning disable CA1862 // Use the 'StringComparison' method overloads to perform case-insensitive string comparisons
                    if (await dbContext.Users
                            .AnyAsync(u => u.NormalizedUsername == newName.ToUpperInvariant() && u.Id != userId)
                            .ConfigureAwait(false))
                    {
                        throw new ArgumentException(string.Format(
                            CultureInfo.InvariantCulture,
                            "A user with the name '{0}' already exists.",
                            newName));
                    }
#pragma warning restore CA1862 // Use the 'StringComparison' method overloads to perform case-insensitive string comparisons

                    user = await UserQuery(dbContext)
                        .AsTracking()
                        .FirstOrDefaultAsync(u => u.Id == userId)
                        .ConfigureAwait(false)
                        ?? throw new ResourceNotFoundException(nameof(userId));
                    user.Username = newName;
                    user.NormalizedUsername = newName.ToUpperInvariant();
                    await UpdateUserInternalAsync(dbContext, user).ConfigureAwait(false);
                }
            }

            var eventArgs = new UserUpdatedEventArgs(user);
            await _eventManager.PublishAsync(eventArgs).ConfigureAwait(false);
            OnUserUpdated?.Invoke(this, eventArgs);
        }

        /// <inheritdoc/>
        public async Task UpdateUserAsync(User user)
        {
            using (await _userLock.LockAsync(user.Id).ConfigureAwait(false))
            {
                var dbContext = await _dbProvider.CreateDbContextAsync().ConfigureAwait(false);
                await using (dbContext.ConfigureAwait(false))
                {
                    // TODO: this is a bit of a hack. Because the user entity can be created in another context, it is maybe tracked elsewhere and navigation properties do not easily move between context. Solution is to use proper DTOs instead.
                    var dbUser = await UserQuery(dbContext)
                        .AsTracking()
                        .FirstOrDefaultAsync(u => u.Id == user.Id)
                        .ConfigureAwait(false)
                        ?? throw new ResourceNotFoundException(nameof(user.Id));

                    dbContext.Entry(dbUser).CurrentValues.SetValues(user);
                    dbUser.Permissions.Clear();
                    foreach (var permission in user.Permissions)
                    {
                        dbUser.Permissions.Add(new Permission(permission.Kind, permission.Value));
                    }

                    dbUser.Preferences.Clear();
                    foreach (var preference in user.Preferences)
                    {
                        dbUser.Preferences.Add(new Preference(preference.Kind, preference.Value));
                    }

                    dbUser.AccessSchedules.Clear();
                    foreach (var accessSchedule in user.AccessSchedules)
                    {
                        dbUser.AccessSchedules.Add(new AccessSchedule(accessSchedule.DayOfWeek, accessSchedule.StartHour, accessSchedule.EndHour, dbUser.Id));
                    }

                    if (user.ProfileImage is null)
                    {
                        if (dbUser.ProfileImage is not null)
                        {
                            dbContext.Remove(dbUser.ProfileImage);
                            dbUser.ProfileImage = null;
                        }
                    }
                    else if (dbUser.ProfileImage is null)
                    {
                        dbUser.ProfileImage = new Tesserafin.Data.Entities.ImageInfo(user.ProfileImage.Path)
                        {
                            LastModified = user.ProfileImage.LastModified
                        };
                    }
                    else
                    {
                        dbUser.ProfileImage.Path = user.ProfileImage.Path;
                        dbUser.ProfileImage.LastModified = user.ProfileImage.LastModified;
                    }

                    await dbContext.SaveChangesAsync().ConfigureAwait(false);
                }
            }
        }

        internal async Task<User> CreateUserInternalAsync(string name, TesserafinDbContext dbContext)
        {
            // TODO: Remove after user item data is migrated.
            var max = await dbContext.Users.AsQueryable().AnyAsync().ConfigureAwait(false)
                ? await dbContext.Users.AsQueryable().Select(u => u.InternalId).MaxAsync().ConfigureAwait(false)
                : 0;

            var user = new User(name)
            {
                InternalId = max + 1
            };

            user.AddDefaultPermissions();
            user.AddDefaultPreferences();

            return user;
        }

        /// <inheritdoc/>
        public async Task<User> CreateUserAsync(string name)
        {
            ThrowIfInvalidUsername(name);

            User newUser;
            var dbContext = await _dbProvider.CreateDbContextAsync().ConfigureAwait(false);
            await using (dbContext.ConfigureAwait(false))
            {
#pragma warning disable CA1862 // Use the 'StringComparison' method overloads to perform case-insensitive string comparisons
                if (await dbContext.Users
                        .AnyAsync(u => u.NormalizedUsername == name.ToUpperInvariant())
                        .ConfigureAwait(false))
                {
                    throw new ArgumentException(string.Format(
                        CultureInfo.InvariantCulture,
                        "A user with the name '{0}' already exists.",
                        name));
                }
#pragma warning restore CA1862 // Use the 'StringComparison' method overloads to perform case-insensitive string comparisons

                newUser = await CreateUserInternalAsync(name, dbContext).ConfigureAwait(false);

                dbContext.Users.Add(newUser);
                await dbContext.SaveChangesAsync().ConfigureAwait(false);
            }

            await _eventManager.PublishAsync(new UserCreatedEventArgs(newUser)).ConfigureAwait(false);

            return newUser;
        }

        /// <inheritdoc/>
        public async Task DeleteUserAsync(Guid userId)
        {
            User? user;
            using (await _userLock.LockAsync(userId).ConfigureAwait(false))
            {
                var dbContext = await _dbProvider.CreateDbContextAsync().ConfigureAwait(false);
                await using (dbContext.ConfigureAwait(false))
                {
                    user = await dbContext.Users
                        .Include(u => u.Permissions)
                        .FirstOrDefaultAsync(u => u.Id.Equals(userId))
                        .ConfigureAwait(false);
                    if (user is null)
                    {
                        throw new ResourceNotFoundException(nameof(userId));
                    }

                    var userCount = await dbContext.Users.CountAsync().ConfigureAwait(false);
                    if (userCount == 1)
                    {
                        throw new InvalidOperationException(string.Format(
                            CultureInfo.InvariantCulture,
                            "The user '{0}' cannot be deleted because there must be at least one user in the system.",
                            user.Username));
                    }

                    if (user.HasPermission(PermissionKind.IsAdministrator)
                        && await dbContext.Users
                            .CountAsync(i => i.Permissions.Any(p => p.Kind == PermissionKind.IsAdministrator && p.Value))
                            .ConfigureAwait(false) == 1)
                    {
                        throw new ArgumentException(
                            string.Format(
                                CultureInfo.InvariantCulture,
                                "The user '{0}' cannot be deleted because there must be at least one admin user in the system.",
                                user.Username),
                            nameof(userId));
                    }

                    dbContext.Users.Remove(user);
                    await dbContext.SaveChangesAsync().ConfigureAwait(false);
                }
            }

            await _eventManager.PublishAsync(new UserDeletedEventArgs(user)).ConfigureAwait(false);
        }

        /// <inheritdoc/>
        public Task ResetPassword(Guid userId)
        {
            return ChangePassword(userId, string.Empty);
        }

        /// <inheritdoc/>
        public async Task ChangePassword(Guid userId, string newPassword, bool mustUpdatePassword = false)
        {
            User dbUser = null!;
            using (await _userLock.LockAsync(userId).ConfigureAwait(false))
            {
                var dbContext = await _dbProvider.CreateDbContextAsync().ConfigureAwait(false);
                await using (dbContext.ConfigureAwait(false))
                {
                    dbUser = await UserQuery(dbContext)
                        .AsTracking()
                        .FirstOrDefaultAsync(u => u.Id == userId)
                        .ConfigureAwait(false)
                        ?? throw new ResourceNotFoundException(nameof(userId));
                    var isAdministrator = dbUser.HasPermission(PermissionKind.IsAdministrator);
                    if ((mustUpdatePassword || isAdministrator) && string.IsNullOrWhiteSpace(newPassword))
                    {
                        throw new ArgumentException("Temporary and administrator passwords must not be empty", nameof(newPassword));
                    }

                    if (isAdministrator && newPassword.Length < IUserManager.MinimumPasswordLength)
                    {
                        throw new ArgumentException($"The password of an administrator must have at least {IUserManager.MinimumPasswordLength} characters", nameof(newPassword));
                    }

                    dbUser.MustUpdatePassword = mustUpdatePassword;
                    dbUser.Password = _passwords.Hash(newPassword);
                    await dbContext.SaveChangesAsync().ConfigureAwait(false);
                }
            }

            await _eventManager.PublishAsync(new UserPasswordChangedEventArgs(dbUser)).ConfigureAwait(false);
        }

        /// <inheritdoc/>
        public UserDto GetUserDto(User user, string? remoteEndPoint = null)
        {
            return new UserDto
            {
                MustUpdatePassword = user.MustUpdatePassword,
                Name = user.Username,
                Id = user.Id,
                ServerId = _appHost.SystemId,
                EnableAutoLogin = user.EnableAutoLogin,
                LastLoginDate = user.LastLoginDate,
                LastActivityDate = user.LastActivityDate,
                PrimaryImageTag = user.ProfileImage is not null ? _imageProcessor.GetImageCacheTag(user) : null,
                Configuration = new UserConfiguration
                {
                    SubtitleMode = user.SubtitleMode,
                    HidePlayedInLatest = user.HidePlayedInLatest,
                    EnableLocalPassword = user.EnableLocalPassword,
                    PlayDefaultAudioTrack = user.PlayDefaultAudioTrack,
                    DisplayCollectionsView = user.DisplayCollectionsView,
                    DisplayMissingEpisodes = user.DisplayMissingEpisodes,
                    AudioLanguagePreference = user.AudioLanguagePreference,
                    RememberAudioSelections = user.RememberAudioSelections,
                    EnableNextEpisodeAutoPlay = user.EnableNextEpisodeAutoPlay,
                    RememberSubtitleSelections = user.RememberSubtitleSelections,
                    SubtitleLanguagePreference = user.SubtitleLanguagePreference ?? string.Empty,
                    OrderedViews = user.GetPreferenceValues<Guid>(PreferenceKind.OrderedViews),
                    GroupedFolders = user.GetPreferenceValues<Guid>(PreferenceKind.GroupedFolders),
                    MyMediaExcludes = user.GetPreferenceValues<Guid>(PreferenceKind.MyMediaExcludes),
                    LatestItemsExcludes = user.GetPreferenceValues<Guid>(PreferenceKind.LatestItemExcludes),
                    ContentPackBrowsingPreference = user.ContentPackBrowsingPreference
                },
                Policy = new UserPolicy
                {
                    MaxParentalRating = user.MaxParentalRatingScore,
                    MaxParentalSubRating = user.MaxParentalRatingSubScore,
                    RemoteClientBitrateLimit = user.RemoteClientBitrateLimit ?? 0,
                    InvalidLoginAttemptCount = user.InvalidLoginAttemptCount,
                    LoginAttemptsBeforeLockout = user.LoginAttemptsBeforeLockout ?? -1,
                    MaxActiveSessions = user.MaxActiveSessions,
                    IsAdministrator = user.HasPermission(PermissionKind.IsAdministrator),
                    IsHidden = user.HasPermission(PermissionKind.IsHidden),
                    IsDisabled = user.HasPermission(PermissionKind.IsDisabled),
                    EnableSharedDeviceControl = user.HasPermission(PermissionKind.EnableSharedDeviceControl),
                    EnableRemoteAccess = user.HasPermission(PermissionKind.EnableRemoteAccess),
                    EnableLiveTvManagement = user.HasPermission(PermissionKind.EnableLiveTvManagement),
                    EnableLiveTvAccess = user.HasPermission(PermissionKind.EnableLiveTvAccess),
                    EnableContentDeletion = user.HasPermission(PermissionKind.EnableContentDeletion),
                    EnableContentDownloading = user.HasPermission(PermissionKind.EnableContentDownloading),
                    EnableAllChannels = user.HasPermission(PermissionKind.EnableAllChannels),
                    EnableAllDevices = user.HasPermission(PermissionKind.EnableAllDevices),
                    EnableAllFolders = user.HasPermission(PermissionKind.EnableAllFolders),
                    EnableRemoteControlOfOtherUsers = user.HasPermission(PermissionKind.EnableRemoteControlOfOtherUsers),
                    EnableCollectionManagement = user.HasPermission(PermissionKind.EnableCollectionManagement),
                    EnableSubtitleManagement = user.HasPermission(PermissionKind.EnableSubtitleManagement),
                    EnableLyricManagement = user.HasPermission(PermissionKind.EnableLyricManagement),
                    EnableContentPackManagement = user.HasPermission(PermissionKind.EnableContentPackManagement),
                    AccessSchedules = user.AccessSchedules.ToArray(),
                    BlockedTags = user.GetPreference(PreferenceKind.BlockedTags),
                    AllowedTags = user.GetPreference(PreferenceKind.AllowedTags),
                    EnabledChannels = user.GetPreferenceValues<Guid>(PreferenceKind.EnabledChannels),
                    EnabledDevices = user.GetPreference(PreferenceKind.EnabledDevices),
                    EnabledFolders = user.GetPreferenceValues<Guid>(PreferenceKind.EnabledFolders),
                    EnableContentDeletionFromFolders = user.GetPreference(PreferenceKind.EnableContentDeletionFromFolders),
                    BlockUnratedItems = user.GetPreferenceValues<UnratedItem>(PreferenceKind.BlockUnratedItems)
                }
            };
        }

        /// <inheritdoc/>
        public async Task<User?> AuthenticateUser(
            string username,
            string password,
            string remoteEndPoint,
            bool isUserSession)
        {
            if (string.IsNullOrWhiteSpace(username))
            {
                _logger.LogInformation("Authentication request without username has been denied (IP: {IP}).", remoteEndPoint);
                throw new ArgumentNullException(nameof(username));
            }

            bool success;
            var user = GetUserByName(username);
            using (await _userLock.LockAsync(user?.Id ?? Guid.Empty).ConfigureAwait(false))
            {
                using var dbContext = _dbProvider.CreateDbContext();

                // Reload the user now that we hold the lock so the RowVersion is current.
                // GetUserByName uses AsNoTracking and the snapshot may be stale if another
                // write (e.g. a concurrent login) incremented RowVersion after our initial load.
                if (user is not null)
                {
                    user = await UserQuery(dbContext).FirstOrDefaultAsync(e => e.Id == user.Id).ConfigureAwait(false) ?? user;
                }

                if (user is null)
                {
                    _logger.LogInformation(
                        "Authentication request for {UserName} has been denied (IP: {IP}).",
                        username.ToSingleLogLine(),
                        remoteEndPoint);
                    throw new AuthenticationException("Invalid username or password entered.");
                }

                success = _passwords.Matches(user, password);
                EnsureMayAuthenticate(user, username, remoteEndPoint);

                if (success)
                {
                    if (_passwords.IsOutdated(user))
                    {
                        var hash = _passwords.Hash(password);
                        await dbContext.Users
                            .Where(e => e.Id == user.Id)
                            .ExecuteUpdateAsync(e => e.SetProperty(f => f.Password, hash))
                            .ConfigureAwait(false);
                    }

                    await RecordSuccessfulSignInAsync(dbContext, user, isUserSession).ConfigureAwait(false);
                }
                else
                {
                    await RecordFailedSignInAsync(dbContext, user.Id, remoteEndPoint).ConfigureAwait(false);
                }
            }

            return success ? user : null;
        }

        /// <inheritdoc/>
        public async Task<User> AuthenticateVerifiedUserAsync(Guid userId, string remoteEndPoint)
        {
            using (await _userLock.LockAsync(userId).ConfigureAwait(false))
            {
                using var dbContext = _dbProvider.CreateDbContext();
                var user = await UserQuery(dbContext).FirstOrDefaultAsync(e => e.Id == userId).ConfigureAwait(false)
                    ?? throw new AuthenticationException("Invalid username or password entered.");
                EnsureMayAuthenticate(user, user.Username, remoteEndPoint);
                await RecordSuccessfulSignInAsync(dbContext, user, true).ConfigureAwait(false);
                return user;
            }
        }

        /// <inheritdoc/>
        public async Task RecordFailedSignInAsync(Guid userId, string remoteEndPoint)
        {
            using (await _userLock.LockAsync(userId).ConfigureAwait(false))
            {
                using var dbContext = _dbProvider.CreateDbContext();
                if (await dbContext.Users.AnyAsync(e => e.Id == userId).ConfigureAwait(false))
                {
                    await RecordFailedSignInAsync(dbContext, userId, remoteEndPoint).ConfigureAwait(false);
                }
            }
        }

        /// <summary>
        /// Refuses a sign-in the user's policy forbids, whatever proved their identity: a disabled account, remote
        /// access when it is off, or a time outside the access schedule.
        /// </summary>
        private void EnsureMayAuthenticate(User user, string username, string remoteEndPoint)
        {
            if (user.HasPermission(PermissionKind.IsDisabled))
            {
                _logger.LogInformation(
                    "Authentication request for {UserName} has been denied because this account is currently disabled (IP: {IP}).",
                    username.ToSingleLogLine(),
                    remoteEndPoint);
                throw new SecurityException(
                    $"The {user.Username} account is currently disabled. Please consult with your administrator.");
            }

            if (!user.HasPermission(PermissionKind.EnableRemoteAccess) &&
                !_networkManager.IsInLocalNetwork(remoteEndPoint))
            {
                _logger.LogInformation(
                    "Authentication request for {UserName} forbidden: remote access disabled and user not in local network (IP: {IP}).",
                    username.ToSingleLogLine(),
                    remoteEndPoint);
                throw new SecurityException("Forbidden.");
            }

            if (!user.IsParentalScheduleAllowed())
            {
                _logger.LogInformation(
                    "Authentication request for {UserName} is not allowed at this time due parental restrictions (IP: {IP}).",
                    username.ToSingleLogLine(),
                    remoteEndPoint);
                throw new SecurityException("User is not allowed access at this time.");
            }
        }

        private async Task RecordSuccessfulSignInAsync(TesserafinDbContext dbContext, User user, bool isUserSession)
        {
            if (isUserSession)
            {
                var date = DateTime.UtcNow;
                await dbContext.Users
                    .Where(e => e.Id == user.Id)
                    .ExecuteUpdateAsync(e => e
                        .SetProperty(f => f.LastActivityDate, date)
                        .SetProperty(f => f.LastLoginDate, date))
                    .ConfigureAwait(false);
            }

            await dbContext.Users
                .Where(e => e.Id == user.Id)
                .ExecuteUpdateAsync(e => e.SetProperty(f => f.InvalidLoginAttemptCount, 0))
                .ConfigureAwait(false);
            _logger.LogInformation("Authentication request for {UserName} has succeeded.", user.Username);
        }

        private async Task RecordFailedSignInAsync(TesserafinDbContext dbContext, Guid userId, string remoteEndPoint)
        {
            // UserQuery does not track, so the failed attempt and any lockout are written
            // through a tracked row; mutating `user` alone would never reach the database.
            var trackedUser = await dbContext.Users
                .Include(e => e.Permissions)
                .FirstAsync(e => e.Id == userId)
                .ConfigureAwait(false);
            trackedUser.InvalidLoginAttemptCount++;
            int? maxInvalidLogins = trackedUser.LoginAttemptsBeforeLockout;
            var lockedOut = maxInvalidLogins.HasValue && trackedUser.InvalidLoginAttemptCount >= maxInvalidLogins;
            if (lockedOut)
            {
                trackedUser.SetPermission(PermissionKind.IsDisabled, true);
            }

            await dbContext.SaveChangesAsync().ConfigureAwait(false);

            if (lockedOut)
            {
                await _eventManager.PublishAsync(new UserLockedOutEventArgs(trackedUser)).ConfigureAwait(false);
                _logger.LogWarning(
                    "Disabling user {Username} due to {Attempts} unsuccessful login attempts.",
                    trackedUser.Username,
                    trackedUser.InvalidLoginAttemptCount);
            }

            _logger.LogInformation(
                "Authentication request for {UserName} has been denied (IP: {IP}).",
                trackedUser.Username,
                remoteEndPoint);
        }

        /// <inheritdoc/>
        public async Task<ForgotPasswordResult> StartForgotPasswordProcess(string enteredUsername, bool isInNetwork)
        {
            var user = string.IsNullOrWhiteSpace(enteredUsername) ? null : GetUserByName(enteredUsername);

            return await _passwordResetPins
                .CreateAsync(enteredUsername, isInNetwork ? user?.Username : null)
                .ConfigureAwait(false);
        }

        /// <inheritdoc/>
        public async Task<PinRedeemResult> RedeemPasswordResetPin(string pin)
        {
            var usersReset = await _passwordResetPins.RedeemAsync(
                pin,
                async username =>
                {
                    var user = GetUserByName(username)
                        ?? throw new ResourceNotFoundException($"User with a username of {username} not found");
                    await ChangePassword(user.Id, pin).ConfigureAwait(false);
                }).ConfigureAwait(false);

            if (usersReset.Count == 0)
            {
                throw new ResourceNotFoundException("No user has asked for a new password with this PIN code");
            }

            return new PinRedeemResult
            {
                Success = true,
                UsersReset = [.. usersReset]
            };
        }

        /// <inheritdoc />
        public async Task InitializeAsync()
        {
            // TODO: Refactor the startup wizard so that it doesn't require a user to already exist.
            var dbContext = await _dbProvider.CreateDbContextAsync().ConfigureAwait(false);
            await using (dbContext.ConfigureAwait(false))
            {
                if (await dbContext.Users.AnyAsync().ConfigureAwait(false))
                {
                    return;
                }

                var defaultName = Environment.UserName;
                if (string.IsNullOrWhiteSpace(defaultName) || !ValidUsernameRegex().IsMatch(defaultName))
                {
                    defaultName = "MyTesserafinUser";
                }

                _logger.LogWarning("No users, creating one with username {UserName}", defaultName);

                var newUser = await CreateUserInternalAsync(defaultName, dbContext).ConfigureAwait(false);
                newUser.SetPermission(PermissionKind.IsAdministrator, true);
                newUser.SetPermission(PermissionKind.EnableContentDeletion, true);
                newUser.SetPermission(PermissionKind.EnableRemoteControlOfOtherUsers, true);

                dbContext.Users.Add(newUser);
                await dbContext.SaveChangesAsync().ConfigureAwait(false);
            }
        }

        /// <inheritdoc/>
        public async Task UpdateConfigurationAsync(Guid userId, UserConfiguration config)
        {
            using (await _userLock.LockAsync(userId).ConfigureAwait(false))
            {
                var dbContext = await _dbProvider.CreateDbContextAsync().ConfigureAwait(false);
                await using (dbContext.ConfigureAwait(false))
                {
                    var user = UserQuery(dbContext)
                                   .AsTracking()
                                   .FirstOrDefault(u => u.Id.Equals(userId))
                               ?? throw new ArgumentException("No user exists with given Id!");

                    user.SubtitleMode = config.SubtitleMode;
                    user.HidePlayedInLatest = config.HidePlayedInLatest;
                    user.EnableLocalPassword = config.EnableLocalPassword;
                    user.PlayDefaultAudioTrack = config.PlayDefaultAudioTrack;
                    user.DisplayCollectionsView = config.DisplayCollectionsView;
                    user.DisplayMissingEpisodes = config.DisplayMissingEpisodes;
                    user.AudioLanguagePreference = config.AudioLanguagePreference;
                    user.RememberAudioSelections = config.RememberAudioSelections;
                    user.EnableNextEpisodeAutoPlay = config.EnableNextEpisodeAutoPlay;
                    user.RememberSubtitleSelections = config.RememberSubtitleSelections;
                    user.SubtitleLanguagePreference = config.SubtitleLanguagePreference;
                    user.ContentPackBrowsingPreference = config.ContentPackBrowsingPreference;

                    user.SetPreference(PreferenceKind.OrderedViews, config.OrderedViews);
                    user.SetPreference(PreferenceKind.GroupedFolders, config.GroupedFolders);
                    user.SetPreference(PreferenceKind.MyMediaExcludes, config.MyMediaExcludes);
                    user.SetPreference(PreferenceKind.LatestItemExcludes, config.LatestItemsExcludes);

                    dbContext.Update(user);
                    await dbContext.SaveChangesAsync().ConfigureAwait(false);
                }
            }
        }

        /// <inheritdoc/>
        public async Task UpdatePolicyAsync(Guid userId, UserPolicy policy)
        {
            using (await _userLock.LockAsync(userId).ConfigureAwait(false))
            {
                var dbContext = await _dbProvider.CreateDbContextAsync().ConfigureAwait(false);
                await using (dbContext.ConfigureAwait(false))
                {
                    var user = UserQuery(dbContext)
                        .AsTracking()
                        .FirstOrDefault(u => u.Id.Equals(userId))
                        ?? throw new ArgumentException("No user exists with given Id!");

                    if (policy.IsAdministrator && !user.HasPermission(PermissionKind.IsAdministrator) && string.IsNullOrEmpty(user.Password))
                    {
                        throw new ArgumentException("An account without a password cannot become an administrator", nameof(policy));
                    }

                    // The default number of login attempts is 3, but for some god forsaken reason it's sent to the server as "0"
                    int? maxLoginAttempts = policy.LoginAttemptsBeforeLockout switch
                    {
                        -1 => null,
                        0 => 3,
                        _ => policy.LoginAttemptsBeforeLockout
                    };

                    user.MaxParentalRatingScore = policy.MaxParentalRating;
                    user.MaxParentalRatingSubScore = policy.MaxParentalSubRating;
                    user.RemoteClientBitrateLimit = policy.RemoteClientBitrateLimit;
                    user.InvalidLoginAttemptCount = policy.InvalidLoginAttemptCount;
                    user.LoginAttemptsBeforeLockout = maxLoginAttempts;
                    user.MaxActiveSessions = policy.MaxActiveSessions;
                    user.SetPermission(PermissionKind.IsAdministrator, policy.IsAdministrator);
                    user.SetPermission(PermissionKind.IsHidden, policy.IsHidden);
                    user.SetPermission(PermissionKind.IsDisabled, policy.IsDisabled);
                    user.SetPermission(PermissionKind.EnableSharedDeviceControl, policy.EnableSharedDeviceControl);
                    user.SetPermission(PermissionKind.EnableRemoteAccess, policy.EnableRemoteAccess);
                    user.SetPermission(PermissionKind.EnableLiveTvManagement, policy.EnableLiveTvManagement);
                    user.SetPermission(PermissionKind.EnableLiveTvAccess, policy.EnableLiveTvAccess);
                    user.SetPermission(PermissionKind.EnableContentDeletion, policy.EnableContentDeletion);
                    user.SetPermission(PermissionKind.EnableContentDownloading, policy.EnableContentDownloading);
                    user.SetPermission(PermissionKind.EnableAllChannels, policy.EnableAllChannels);
                    user.SetPermission(PermissionKind.EnableAllDevices, policy.EnableAllDevices);
                    user.SetPermission(PermissionKind.EnableAllFolders, policy.EnableAllFolders);
                    user.SetPermission(PermissionKind.EnableRemoteControlOfOtherUsers, policy.EnableRemoteControlOfOtherUsers);
                    user.SetPermission(PermissionKind.EnableCollectionManagement, policy.EnableCollectionManagement);
                    user.SetPermission(PermissionKind.EnableSubtitleManagement, policy.EnableSubtitleManagement);
                    user.SetPermission(PermissionKind.EnableLyricManagement, policy.EnableLyricManagement);
                    user.SetPermission(PermissionKind.EnableContentPackManagement, policy.EnableContentPackManagement);

                    user.AccessSchedules.Clear();
                    foreach (var policyAccessSchedule in policy.AccessSchedules)
                    {
                        user.AccessSchedules.Add(policyAccessSchedule);
                    }

                    // TODO: fix this at some point
                    user.SetPreference(PreferenceKind.BlockUnratedItems, policy.BlockUnratedItems ?? Array.Empty<UnratedItem>());
                    user.SetPreference(PreferenceKind.BlockedTags, policy.BlockedTags);
                    user.SetPreference(PreferenceKind.AllowedTags, policy.AllowedTags);
                    user.SetPreference(PreferenceKind.EnabledChannels, policy.EnabledChannels);
                    user.SetPreference(PreferenceKind.EnabledDevices, policy.EnabledDevices);
                    user.SetPreference(PreferenceKind.EnabledFolders, policy.EnabledFolders);
                    user.SetPreference(PreferenceKind.EnableContentDeletionFromFolders, policy.EnableContentDeletionFromFolders);

                    dbContext.Update(user);
                    await dbContext.SaveChangesAsync().ConfigureAwait(false);
                }
            }
        }

        /// <inheritdoc/>
        public async Task ClearProfileImageAsync(User user)
        {
            if (user.ProfileImage is null)
            {
                return;
            }

            using (await _userLock.LockAsync(user.Id).ConfigureAwait(false))
            {
                var dbContext = await _dbProvider.CreateDbContextAsync().ConfigureAwait(false);
                await using (dbContext.ConfigureAwait(false))
                {
                    dbContext.Remove(user.ProfileImage);
                    await dbContext.SaveChangesAsync().ConfigureAwait(false);
                }

                user.ProfileImage = null;
            }
        }

        internal static void ThrowIfInvalidUsername(string name)
        {
            if (!string.IsNullOrWhiteSpace(name) && ValidUsernameRegex().IsMatch(name))
            {
                return;
            }

            throw new ArgumentException("Usernames can contain unicode symbols, numbers (0-9), dashes (-), underscores (_), apostrophes ('), and periods (.)", nameof(name));
        }

        private async Task UpdateUserInternalAsync(TesserafinDbContext dbContext, User user)
        {
            dbContext.Users.Attach(user);
            dbContext.Entry(user).State = EntityState.Modified;
            await dbContext.SaveChangesAsync().ConfigureAwait(false);
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        /// <summary>
        /// Disposes all members of this class.
        /// </summary>
        /// <param name="disposing">Defines if the class has been cleaned up by a dispose or finalizer.</param>
        protected virtual void Dispose(bool disposing)
        {
            if (disposing)
            {
                _userLock.Dispose();
            }
        }

        internal sealed class LockHelper : IDisposable
        {
            private readonly AsyncKeyedLocker<Guid> _userLock = new();

            private bool _disposed;

            public static AsyncLocal<int> IsNestedLock { get; set; } = new();

            public bool ShouldLock()
            {
                return IsNestedLock.Value == 0;
            }

            public ValueTask<IDisposable> LockAsync(Guid key)
            {
                ThrowIfDisposed();
                var isNested = LockHelper.IsNestedLock.Value != 0;
                LockHelper.IsNestedLock.Value = LockHelper.IsNestedLock.Value + 1;
                if (isNested)
                {
                    return new ValueTask<IDisposable>(new LockHandle { Parent = null });
                }

                return AcquireLockAsync(key);
            }

            private async ValueTask<IDisposable> AcquireLockAsync(Guid key)
            {
                var lockHandle = await _userLock.LockAsync(key, true).ConfigureAwait(false);
                return new LockHandle { Parent = lockHandle };
            }

            public void Dispose()
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                _userLock.Dispose();
            }

            private void ThrowIfDisposed()
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
            }

            private sealed class LockHandle : IDisposable
            {
                public required IDisposable? Parent { get; init; }

                public void Dispose()
                {
                    Parent?.Dispose();
                    LockHelper.IsNestedLock.Value = LockHelper.IsNestedLock.Value - 1;

                    if (LockHelper.IsNestedLock.Value < 0)
                    {
                        throw new InvalidOperationException("Mismatched locking detected. Threads internal NestedLock is less then 0 which should not be possible.");
                    }
                }
            }
        }
    }
}
