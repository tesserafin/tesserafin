using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Fido2NetLib;
using Fido2NetLib.Objects;
using Fido2NetLib.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Tesserafin.Common.Extensions;
using Tesserafin.Controller;
using Tesserafin.Controller.Authentication;
using Tesserafin.Controller.Configuration;
using Tesserafin.Controller.Library;
using Tesserafin.Controller.Passkeys;
using Tesserafin.Data.Entities;
using Tesserafin.Database.Implementations;
using Tesserafin.Database.Implementations.ModelConfiguration;
using Tesserafin.Extensions;
using Tesserafin.Model.Passkeys;

namespace Tesserafin.Server.Core.Passkeys;

/// <summary>Registers and manages passkeys (RFC-0012 §4).</summary>
public sealed class PasskeyManager : IPasskeyManager
{
    private const int UserHandleLength = 32;

    // Display names for a few well-known authenticator models; anything else shows no model.
    private static readonly Dictionary<Guid, string> _models = new()
    {
        [new Guid("ea9b8d66-4d01-1d21-3ce4-b6b48cb575d4")] = "Google Password Manager",
        [new Guid("fbfc3007-154e-4ecc-8c0b-6e020557d7bd")] = "iCloud Keychain",
        [new Guid("08987058-cadc-4b81-b6e1-30de50dcbe96")] = "Windows Hello",
        [new Guid("bada5566-a7aa-401f-bd96-45619a55120d")] = "1Password",
    };

    private readonly IDbContextFactory<TesserafinDbContext> _dbFactory;
    private readonly IServerConfigurationManager _configuration;
    private readonly IServerApplicationHost _host;
    private readonly IUserManager _users;
    private readonly PasskeyCeremonyStore _ceremonies;
    private readonly TimeProvider _time;
    private readonly ILogger<PasskeyManager> _logger;

    /// <summary>Initializes a new instance of the <see cref="PasskeyManager"/> class.</summary>
    /// <param name="dbFactory">The database.</param>
    /// <param name="configuration">The server configuration.</param>
    /// <param name="host">The application host, for the server name shown by authenticators.</param>
    /// <param name="users">The user manager.</param>
    /// <param name="ceremonies">The pending ceremonies.</param>
    /// <param name="time">The clock.</param>
    /// <param name="logger">The logger.</param>
    public PasskeyManager(
        IDbContextFactory<TesserafinDbContext> dbFactory,
        IServerConfigurationManager configuration,
        IServerApplicationHost host,
        IUserManager users,
        PasskeyCeremonyStore ceremonies,
        TimeProvider time,
        ILogger<PasskeyManager> logger)
    {
        _dbFactory = dbFactory;
        _configuration = configuration;
        _host = host;
        _users = users;
        _ceremonies = ceremonies;
        _time = time;
        _logger = logger;
    }

    /// <inheritdoc/>
    public bool IsActive => PasskeyDomain.Get(_configuration) is not null;

    /// <inheritdoc/>
    public PasskeyCeremony BeginRegistration(Guid userId)
    {
        var fido = CreateFido2();
        var user = _users.GetUserById(userId) ?? throw new ResourceNotFoundException("Unknown user.");

        using var db = _dbFactory.CreateDbContext();
        var existing = db.PasskeyCredentials.AsNoTracking()
            .Where(p => p.UserId.Equals(userId))
            .Select(p => new { p.CredentialId, p.UserHandle })
            .ToList();
        var userHandle = existing.FirstOrDefault()?.UserHandle ?? RandomNumberGenerator.GetBytes(UserHandleLength);

        var options = fido.RequestNewCredential(new RequestNewCredentialParams
        {
            User = new Fido2User { Id = userHandle, Name = user.Username, DisplayName = user.Username },
            ExcludeCredentials = existing.Select(p => new PublicKeyCredentialDescriptor(p.CredentialId)).ToList(),
            AuthenticatorSelection = new AuthenticatorSelection
            {
                ResidentKey = ResidentKeyRequirement.Required,
                UserVerification = UserVerificationRequirement.Required
            },
            AttestationPreference = AttestationConveyancePreference.None
        });

        var ceremonyId = _ceremonies.Add(userId, options);
        return new PasskeyCeremony(ceremonyId, JsonSerializer.SerializeToElement(options, FidoModelSerializerContext.Default.CredentialCreateOptions));
    }

    /// <inheritdoc/>
    public async Task<PasskeyDto> CompleteRegistrationAsync(Guid userId, Guid ceremonyId, JsonElement credential, string? name, string? deviceName, CancellationToken cancellationToken)
    {
        GetDomain();
        if (_ceremonies.Take(ceremonyId, userId) is not CredentialCreateOptions options)
        {
            throw new ArgumentException("This passkey registration expired or was already used. Start again.");
        }

        AuthenticatorAttestationRawResponse? response;
        try
        {
            response = credential.Deserialize<AuthenticatorAttestationRawResponse>();
        }
        catch (JsonException)
        {
            response = null;
        }

        if (response is null)
        {
            throw new ArgumentException("The passkey answer is not a WebAuthn credential.");
        }

        RegisteredPublicKeyCredential registered;
        try
        {
            registered = await CreateFido2(response.Response?.ClientDataJson).MakeNewCredentialAsync(
                new MakeNewCredentialParams
                {
                    AttestationResponse = response,
                    OriginalOptions = options,
                    IsCredentialIdUniqueToUserCallback = IsCredentialIdNewAsync
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (Fido2VerificationException ex)
        {
            _logger.LogInformation("Refused a passkey registration for user {UserId}: {Reason}", userId, ex.Message.ToSingleLogLine());
            throw new ArgumentException("The passkey could not be verified.", ex);
        }

        var model = _models.GetValueOrDefault(registered.AaGuid);
        var entity = new PasskeyCredential
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            CredentialId = registered.Id,
            PublicKey = registered.PublicKey,
            UserHandle = options.User.Id,
            SignCount = registered.SignCount,
            Transports = registered.Transports is { Length: > 0 } t ? string.Join(',', t.Select(x => x.ToString())) : null,
            AaGuid = registered.AaGuid,
            BackupEligible = registered.IsBackupEligible,
            BackedUp = registered.IsBackedUp,
            Name = CleanName(name) ?? model ?? CleanName(deviceName) ?? "Passkey",
            CreatedAt = _time.GetUtcNow().UtcDateTime
        };

        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        db.PasskeyCredentials.Add(entity);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        _logger.LogInformation("User {UserId} registered passkey {PasskeyId} ({PasskeyName})", userId, entity.Id, entity.Name.ToSingleLogLine());
        return ToDto(entity);
    }

    /// <inheritdoc/>
    public PasskeyCeremony BeginSignIn()
    {
        var options = CreateFido2().GetAssertionOptions(new GetAssertionOptionsParams
        {
            AllowedCredentials = [],
            UserVerification = UserVerificationRequirement.Required
        });

        var ceremonyId = _ceremonies.Add(Guid.Empty, options);
        return new PasskeyCeremony(ceremonyId, JsonSerializer.SerializeToElement(options, FidoModelSerializerContext.Default.AssertionOptions));
    }

    /// <inheritdoc/>
    public async Task<PasskeySignIn> VerifySignInAsync(Guid ceremonyId, JsonElement credential, string? deviceName, string remoteEndPoint, CancellationToken cancellationToken)
    {
        GetDomain();
        if (_ceremonies.Take(ceremonyId, Guid.Empty) is not AssertionOptions options)
        {
            throw Refused();
        }

        AuthenticatorAssertionRawResponse? response;
        try
        {
            response = credential.Deserialize(FidoModelSerializerContext.Default.AuthenticatorAssertionRawResponse);
        }
        catch (JsonException)
        {
            response = null;
        }

        if (response?.RawId is not { Length: > 0 } credentialId)
        {
            throw Refused();
        }

        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var passkey = await db.PasskeyCredentials.FirstOrDefaultAsync(p => p.CredentialId == credentialId, cancellationToken).ConfigureAwait(false);
        if (passkey is null)
        {
            _logger.LogInformation("Refused a passkey sign-in with an unknown passkey (IP: {IP})", remoteEndPoint.ToSingleLogLine());
            throw Refused();
        }

        VerifyAssertionResult result;
        try
        {
            result = await CreateFido2(response.Response?.ClientDataJson).MakeAssertionAsync(
                new MakeAssertionParams
                {
                    AssertionResponse = response,
                    OriginalOptions = options,
                    StoredPublicKey = passkey.PublicKey,
                    StoredSignatureCounter = passkey.SignCount,
                    IsUserHandleOwnerOfCredentialIdCallback = (args, _) => Task.FromResult(
                        args.UserHandle.AsSpan().SequenceEqual(passkey.UserHandle)
                        && args.CredentialId.AsSpan().SequenceEqual(passkey.CredentialId))
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (Fido2VerificationException ex)
        {
            _logger.LogWarning("Refused a sign-in with passkey {PasskeyId} of user {UserId} (IP: {IP}): {Reason}", passkey.Id, passkey.UserId, remoteEndPoint.ToSingleLogLine(), ex.Message.ToSingleLogLine());
            await _users.RecordFailedSignInAsync(passkey.UserId, remoteEndPoint).ConfigureAwait(false);
            throw Refused();
        }

        passkey.SignCount = result.SignCount;
        passkey.BackedUp = result.IsBackedUp;
        passkey.LastUsedAt = _time.GetUtcNow().UtcDateTime;
        passkey.LastUsedDeviceName = CleanName(deviceName);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        _logger.LogInformation("User {UserId} signed in with passkey {PasskeyId} ({PasskeyName}) (IP: {IP})", passkey.UserId, passkey.Id, passkey.Name.ToSingleLogLine(), remoteEndPoint.ToSingleLogLine());
        return new PasskeySignIn(passkey.UserId, passkey.Id, passkey.Name);
    }

    /// <inheritdoc/>
    public IReadOnlyList<PasskeyDto> GetPasskeys(Guid userId)
    {
        using var db = _dbFactory.CreateDbContext();
        return db.PasskeyCredentials.AsNoTracking()
            .Where(p => p.UserId.Equals(userId))
            .OrderByDescending(p => p.CreatedAt)
            .AsEnumerable()
            .Select(ToDto)
            .ToList();
    }

    /// <inheritdoc/>
    public PasskeyDto Rename(Guid userId, Guid passkeyId, string name)
    {
        var clean = CleanName(name) ?? throw new ArgumentException("A passkey needs a name.", nameof(name));
        using var db = _dbFactory.CreateDbContext();
        var passkey = Find(db, userId, passkeyId);
        passkey.Name = clean;
        db.SaveChanges();
        return ToDto(passkey);
    }

    /// <inheritdoc/>
    public void Delete(Guid userId, Guid passkeyId)
    {
        using var db = _dbFactory.CreateDbContext();
        db.PasskeyCredentials.Remove(Find(db, userId, passkeyId));
        db.SaveChanges();
        _logger.LogInformation("Deleted passkey {PasskeyId} of user {UserId}", passkeyId, userId);
    }

    /// <inheritdoc/>
    public int DeleteAll(Guid userId)
    {
        using var db = _dbFactory.CreateDbContext();
        var count = db.PasskeyCredentials.Where(p => p.UserId.Equals(userId)).ExecuteDelete();
        _logger.LogInformation("Deleted all {Count} passkeys of user {UserId}", count, userId);
        return count;
    }

    private static AuthenticationException Refused() => new("The passkey did not sign you in.");

    private static PasskeyCredential Find(TesserafinDbContext db, Guid userId, Guid passkeyId)
        => db.PasskeyCredentials.FirstOrDefault(p => p.Id.Equals(passkeyId) && p.UserId.Equals(userId))
            ?? throw new ResourceNotFoundException("Unknown passkey.");

    private static string? CleanName(string? name)
    {
        var trimmed = name?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        return trimmed.Length <= PasskeyCredentialConfiguration.NameMaxLength
            ? trimmed
            : trimmed[..PasskeyCredentialConfiguration.NameMaxLength];
    }

    private static PasskeyDto ToDto(PasskeyCredential p)
        => new(p.Id, p.Name, _models.GetValueOrDefault(p.AaGuid), p.BackedUp, p.CreatedAt, p.LastUsedAt, p.LastUsedDeviceName);

    private async Task<bool> IsCredentialIdNewAsync(IsCredentialIdUniqueToUserParams args, CancellationToken cancellationToken)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        return !await db.PasskeyCredentials.AnyAsync(p => p.CredentialId == args.CredentialId, cancellationToken).ConfigureAwait(false);
    }

    private string GetDomain()
        => PasskeyDomain.Get(_configuration) ?? throw new ResourceNotFoundException("Passkeys need a domain for this server.");

    private Fido2 CreateFido2(ReadOnlyMemory<byte> clientData = default)
    {
        var domain = GetDomain();
        return new Fido2(new Fido2Configuration
        {
            RPID = domain,
            RPName = _host.FriendlyName,
            Origins = new HashSet<string> { PasskeyDomain.GetExpectedOrigin(clientData, domain) }
        });
    }
}
