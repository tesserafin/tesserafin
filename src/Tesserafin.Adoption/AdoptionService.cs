using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Tesserafin.Adoption.Capture;
using Tesserafin.Adoption.Jellyfin;
using Tesserafin.Adoption.Planning;
using Tesserafin.Adoption.Plex;
using Tesserafin.Common.Configuration;
using Tesserafin.Common.Net;
using Tesserafin.Controller.Adoption;
using Tesserafin.Controller.Library;
using Tesserafin.Data.Entities;
using Tesserafin.Database.Implementations;
using Tesserafin.Model.Adoption;
using Tesserafin.Model.Querying;

namespace Tesserafin.Adoption;

/// <summary>
/// The server-side import (RFC-0010): capture and plan here, apply and rollback in the
/// other part.
/// </summary>
/// <remarks>
/// <para>The API key lives only in the closure of the running capture. It is never stored, logged,
/// returned, or part of a plan; once the capture ends it is unreachable.</para>
/// <para>One capture, apply or rollback runs at a time. A session left in
/// <see cref="AdoptionSessionState.Capturing"/> by a server stop is reported as
/// <see cref="AdoptionFailureReason.Interrupted"/>; an apply or rollback, as interrupted.</para>
/// </remarks>
public sealed partial class AdoptionService : IAdoptionService, IDisposable
{
    /// <summary>
    /// How long a session is kept.
    /// </summary>
    public static readonly TimeSpan SessionLifetime = TimeSpan.FromDays(30);

    /// <summary>
    /// The longest a capture may run.
    /// </summary>
    public static readonly TimeSpan CaptureBudget = TimeSpan.FromMinutes(30);

    private const int MaxRecordPage = 500;

    private static readonly JsonSerializerOptions _storage = new();

    private readonly IDbContextFactory<TesserafinDbContext> _dbProvider;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly LibraryTarget _target;
    private readonly IUserManager _userManager;
    private readonly IUserDataManager _userDataManager;
    private readonly ILibraryStructureReader _libraryStructure;
    private readonly IApplicationPaths _paths;
    private readonly ILogger<AdoptionService> _logger;
    private readonly TimeProvider _timeProvider;
    private readonly CancellationToken _stopping;
    private readonly ConcurrentDictionary<Guid, (AdoptionSessionState State, CancellationTokenSource Stop)> _running = new();
    private readonly Lock _startLock = new();
    private (Guid SessionId, string Sha256, List<AdoptionPlanRecordDto> Records)? _recordCache;

    /// <summary>
    /// Initializes a new instance of the <see cref="AdoptionService"/> class.
    /// </summary>
    /// <param name="dbProvider">The database context factory.</param>
    /// <param name="httpClientFactory">The HTTP client factory.</param>
    /// <param name="libraryManager">The library manager.</param>
    /// <param name="userManager">The user manager.</param>
    /// <param name="userDataManager">The user data manager.</param>
    /// <param name="libraryStructure">The library structure, for the libraries a new account may see.</param>
    /// <param name="paths">The application paths.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="timeProvider">The time provider.</param>
    /// <param name="lifetime">The application lifetime.</param>
    public AdoptionService(
        IDbContextFactory<TesserafinDbContext> dbProvider,
        IHttpClientFactory httpClientFactory,
        ILibraryManager libraryManager,
        IUserManager userManager,
        IUserDataManager userDataManager,
        ILibraryStructureReader libraryStructure,
        IApplicationPaths paths,
        ILogger<AdoptionService> logger,
        TimeProvider timeProvider,
        IHostApplicationLifetime lifetime)
    {
        _dbProvider = dbProvider;
        _httpClientFactory = httpClientFactory;
        _target = new LibraryTarget(libraryManager, userManager, userDataManager);
        _userManager = userManager;
        _userDataManager = userDataManager;
        _libraryStructure = libraryStructure;
        _paths = paths;
        _logger = logger;
        _timeProvider = timeProvider;
        _stopping = lifetime.ApplicationStopping;
    }

    /// <inheritdoc/>
    public async Task<AdoptionSessionDto> StartAsync(Guid administratorId, AdoptionSource source, string serverUrl, string apiKey, CancellationToken cancellationToken)
    {
        if (!Enum.IsDefined(source))
        {
            throw new AdoptionRequestException("source-unknown");
        }

        var baseUri = SourceEndpointPolicy.ParseServerUrl(serverUrl);
        var key = SourceEndpointPolicy.ValidateApiKey(apiKey);
        var now = _timeProvider.GetUtcNow().UtcDateTime;

        var session = new AdoptionSession
        {
            Id = Guid.NewGuid(),
            CreatedByUserId = administratorId,
            CreatedAt = now,
            UpdatedAt = now,
            State = (int)AdoptionSessionState.Capturing,
            Source = (int)source,
            SourceUrl = baseUri.AbsoluteUri.TrimEnd('/')
        };

        var stop = Begin(session.Id, AdoptionSessionState.Capturing);
        var started = false;
        try
        {
            var dbContext = await _dbProvider.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await using (dbContext.ConfigureAwait(false))
            {
                var expired = now - SessionLifetime;
                await dbContext.AdoptionSessions
                    .Where(s => s.CreatedAt < expired && !HoldsChanges.Contains(s.State))
                    .ExecuteDeleteAsync(cancellationToken)
                    .ConfigureAwait(false);
                dbContext.AdoptionSessions.Add(session);
                await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }

            // Owned by the capture, which disposes it when it ends.
            stop.CancelAfter(CaptureBudget);
            _ = Task.Run(() => CaptureAsync(session.Id, source, baseUri, key, stop), CancellationToken.None);
            started = true;
        }
        finally
        {
            if (!started)
            {
                End(session.Id, stop);
            }
        }

        return ToDto(session);
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<AdoptionSessionDto>> GetSessionsAsync(CancellationToken cancellationToken)
    {
        var before = _running.ToDictionary(r => r.Key, r => (AdoptionSessionState?)r.Value.State);
        var dbContext = await _dbProvider.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (dbContext.ConfigureAwait(false))
        {
            var sessions = await dbContext.AdoptionSessions
                .AsNoTracking()
                .OrderByDescending(s => s.CreatedAt)
                .Select(s => new AdoptionSession
                {
                    Id = s.Id,
                    CreatedByUserId = s.CreatedByUserId,
                    CreatedAt = s.CreatedAt,
                    UpdatedAt = s.UpdatedAt,
                    State = s.State,
                    Failure = s.Failure,
                    Source = s.Source,
                    SourceUrl = s.SourceUrl,
                    SourceServerId = s.SourceServerId,
                    SourceServerName = s.SourceServerName,
                    SourceVersion = s.SourceVersion,
                    ItemCount = s.ItemCount,
                    PlanSha256 = s.PlanSha256
                })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            return sessions.Select(s => ToDto(Settle(s, before.GetValueOrDefault(s.Id)))).ToList();
        }
    }

    /// <inheritdoc/>
    public async Task<AdoptionSessionDto?> GetSessionAsync(Guid sessionId, CancellationToken cancellationToken)
    {
        var before = GetRunning(sessionId);
        var dbContext = await _dbProvider.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (dbContext.ConfigureAwait(false))
        {
            var session = await LoadLightAsync(dbContext, sessionId, cancellationToken).ConfigureAwait(false);
            if (session is null)
            {
                return null;
            }

            var stored = session.State;
            Settle(session, before);
            if (session.State is (int)AdoptionSessionState.Failed or (int)AdoptionSessionState.ApplyInterrupted or (int)AdoptionSessionState.RollbackInterrupted
                && session.State != stored)
            {
                await dbContext.AdoptionSessions
                    .Where(s => s.Id.Equals(sessionId) && s.State == stored)
                    .ExecuteUpdateAsync(
                        u => u.SetProperty(s => s.State, session.State)
                            .SetProperty(s => s.Failure, session.Failure),
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            var dto = ToDto(session);
            dto.Progress = await CountProgressAsync(dbContext, session, cancellationToken).ConfigureAwait(false);
            return dto;
        }
    }

    /// <inheritdoc/>
    public async Task<AdoptionPlanDto> PlanAsync(Guid sessionId, AdoptionMappingDto mapping, CancellationToken cancellationToken)
    {
        var dbContext = await _dbProvider.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (dbContext.ConfigureAwait(false))
        {
            var session = await dbContext.AdoptionSessions.FirstOrDefaultAsync(s => s.Id.Equals(sessionId), cancellationToken).ConfigureAwait(false)
                ?? throw new AdoptionSessionNotFoundException();
            if (session.State is not ((int)AdoptionSessionState.Captured or (int)AdoptionSessionState.Planned) || session.Capture is null)
            {
                throw new AdoptionRequestException("session-not-captured") { IsConflict = true };
            }

            var capture = Decompress<SourceCapture>(session.Capture);
            var users = _target.GetUsers();
            var validated = AdoptionMappingValidator.Validate(mapping, capture, users);
            var plan = AdoptionPlanner.Build(capture, _target.GetItems(), validated, _target);

            var now = _timeProvider.GetUtcNow().UtcDateTime;
            var sha = Digest(session.Capture, validated, plan);
            var summary = new AdoptionPlanDto
            {
                SessionId = session.Id,
                Sha256 = sha,
                BuiltAt = now,
                Accounts = plan.Accounts,
                StatusCounts = plan.Records.GroupBy(r => r.Status).OrderBy(g => g.Key).ToDictionary(g => g.Key, g => g.Count())
            };

            session.Mapping = JsonSerializer.Serialize(mapping, _storage);
            session.Plan = Compress(plan.Records);
            session.PlanSummary = JsonSerializer.Serialize(summary, _storage);
            session.PlanSha256 = sha;
            session.State = (int)AdoptionSessionState.Planned;
            session.UpdatedAt = now;
            await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

            _recordCache = (session.Id, sha, plan.Records);
            return summary;
        }
    }

    /// <inheritdoc/>
    public async Task<AdoptionPlanDto?> GetPlanAsync(Guid sessionId, CancellationToken cancellationToken)
    {
        var dbContext = await _dbProvider.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (dbContext.ConfigureAwait(false))
        {
            var row = await dbContext.AdoptionSessions
                .AsNoTracking()
                .Where(s => s.Id.Equals(sessionId))
                .Select(s => new { s.PlanSummary })
                .FirstOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false)
                ?? throw new AdoptionSessionNotFoundException();
            return row.PlanSummary is null ? null : JsonSerializer.Deserialize<AdoptionPlanDto>(row.PlanSummary, _storage);
        }
    }

    /// <inheritdoc/>
    public async Task<QueryResult<AdoptionPlanRecordDto>?> GetPlanRecordsAsync(
        Guid sessionId,
        string? sourceUserId,
        AdoptionRecordCategory? category,
        int startIndex,
        int limit,
        CancellationToken cancellationToken)
    {
        var records = await LoadRecordsAsync(sessionId, cancellationToken).ConfigureAwait(false);
        if (records is null)
        {
            return null;
        }

        records = await WithOutcomesAsync(sessionId, records, cancellationToken).ConfigureAwait(false);
        var filtered = records
            .Where(r => sourceUserId is null || string.Equals(r.SourceUserId, sourceUserId, StringComparison.Ordinal))
            .Where(r => category is null || r.Category == category)
            .ToList();
        var start = Math.Clamp(startIndex, 0, filtered.Count);
        var page = filtered.Skip(start).Take(Math.Clamp(limit, 1, MaxRecordPage)).ToList();
        return new QueryResult<AdoptionPlanRecordDto>(start, filtered.Count, page);
    }

    /// <inheritdoc/>
    public async Task<bool> DeleteSessionAsync(Guid sessionId, CancellationToken cancellationToken)
    {
        // The journal is the only way back: a session whose changes are not undone is kept.
        await EnsureNoChangesAsync(sessionId, cancellationToken).ConfigureAwait(false);
        if (_running.TryRemove(sessionId, out var operation))
        {
            await operation.Stop.CancelAsync().ConfigureAwait(false);
        }

        if (_recordCache is { } cachedPlan && cachedPlan.SessionId.Equals(sessionId))
        {
            _recordCache = null;
        }

        var dbContext = await _dbProvider.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (dbContext.ConfigureAwait(false))
        {
            return await dbContext.AdoptionSessions.Where(s => s.Id.Equals(sessionId)).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false) > 0;
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        foreach (var operation in _running.Values)
        {
            operation.Stop.Cancel();
        }
    }

    internal static string Digest(byte[] capture, ValidatedMapping mapping, AdoptionPlan plan)
    {
        var document = new
        {
            CaptureSha256 = Convert.ToHexStringLower(SHA256.HashData(capture)),
            Users = mapping.Users.OrderBy(u => u.Key, StringComparer.Ordinal).Select(u => u.Value).ToList(),
            Paths = mapping.Paths.Select(p => new[] { p.Source, p.Target }).ToList(),
            plan.Accounts,
            plan.Records
        };
        return Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(document, _storage)));
    }

    internal static byte[] Compress<T>(T value)
    {
        using var buffer = new MemoryStream();
        using (var gzip = new GZipStream(buffer, CompressionLevel.Optimal, leaveOpen: true))
        {
            JsonSerializer.Serialize(gzip, value, _storage);
        }

        return buffer.ToArray();
    }

    internal static T Decompress<T>(byte[] value)
    {
        using var buffer = new MemoryStream(value);
        using var gzip = new GZipStream(buffer, CompressionMode.Decompress);
        return JsonSerializer.Deserialize<T>(gzip, _storage) ?? throw new InvalidDataException("Empty adoption document.");
    }

    private async Task<SourceCapture> ReadAsync(AdoptionSource source, Uri baseUri, string apiKey, CancellationToken cancellationToken)
    {
        var client = _httpClientFactory.CreateClient(NamedClient.Adoption);
        if (source == AdoptionSource.Jellyfin)
        {
            return await JellyfinCapturer.CaptureAsync(JellyfinCapturer.CreateReader(client, baseUri, apiKey), cancellationToken).ConfigureAwait(false);
        }

        // Plex copies its database before it answers, which takes minutes for a large one.
        client.Timeout = CaptureBudget;
        var folder = Path.Combine(_paths.CachePath, "import-" + Guid.NewGuid().ToString("N"));
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(folder);
        }
        else
        {
            Directory.CreateDirectory(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        try
        {
            return await PlexCapturer.CaptureAsync(PlexCapturer.CreateReader(client, baseUri, apiKey), folder, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    private async Task CaptureAsync(Guid sessionId, AdoptionSource source, Uri baseUri, string apiKey, CancellationTokenSource cts)
    {
        AdoptionFailureReason? failure = null;
        try
        {
            var capture = await ReadAsync(source, baseUri, apiKey, cts.Token).ConfigureAwait(false);
            var targetItems = _target.GetItems();
            var targetUsers = _target.GetUsers();
            var summary = new AdoptionSessionSummary
            {
                Users = capture.Users
                    .Select(u => new AdoptionSourceUserDto { Id = u.Id, Name = u.Name, StateCount = capture.States.GetValueOrDefault(u.Id)?.Count ?? 0 })
                    .ToList(),
                Libraries = capture.Libraries,
                SuggestedMapping = AdoptionMappingSuggester.Suggest(capture, targetItems, targetUsers)
            };
            var compressed = Compress(capture);

            var dbContext = await _dbProvider.CreateDbContextAsync(cts.Token).ConfigureAwait(false);
            await using (dbContext.ConfigureAwait(false))
            {
                await dbContext.AdoptionSessions
                    .Where(s => s.Id.Equals(sessionId))
                    .ExecuteUpdateAsync(
                        u => u.SetProperty(s => s.State, (int)AdoptionSessionState.Captured)
                            .SetProperty(s => s.SourceServerId, capture.ServerId)
                            .SetProperty(s => s.SourceServerName, capture.ServerName)
                            .SetProperty(s => s.SourceVersion, capture.Version)
                            .SetProperty(s => s.ItemCount, capture.Items.Count)
                            .SetProperty(s => s.Summary, JsonSerializer.Serialize(summary, _storage))
                            .SetProperty(s => s.Capture, compressed)
                            .SetProperty(s => s.UpdatedAt, _timeProvider.GetUtcNow().UtcDateTime),
                        cts.Token)
                    .ConfigureAwait(false);
            }

            _logger.LogInformation("Import session {SessionId} captured {ItemCount} items", sessionId, capture.Items.Count);
        }
        catch (CaptureException ex)
        {
            failure = ex.Reason;
        }
        catch (OperationCanceledException)
        {
            // Deleted (row already gone), budget exhausted, or server stopping.
            failure = _stopping.IsCancellationRequested ? AdoptionFailureReason.Interrupted : AdoptionFailureReason.LimitExceeded;
        }
        catch (Exception ex)
        {
            // Log the type only: a message could quote source data.
            _logger.LogError("Import session {SessionId} capture failed unexpectedly ({ExceptionType})", sessionId, ex.GetType().Name);
            failure = AdoptionFailureReason.InvalidResponse;
        }
        finally
        {
            // Record the outcome before leaving the running set: a poll that sees neither a
            // running capture nor an outcome would wrongly report the session interrupted.
            if (failure is { } reason)
            {
                _logger.LogWarning("Import session {SessionId} capture refused: {Reason}", sessionId, reason);
                await MarkFailedAsync(sessionId, reason).ConfigureAwait(false);
            }

            End(sessionId, cts);
        }
    }

    private async Task MarkFailedAsync(Guid sessionId, AdoptionFailureReason reason)
    {
        try
        {
            var dbContext = await _dbProvider.CreateDbContextAsync(CancellationToken.None).ConfigureAwait(false);
            await using (dbContext.ConfigureAwait(false))
            {
                await dbContext.AdoptionSessions
                    .Where(s => s.Id.Equals(sessionId) && s.State == (int)AdoptionSessionState.Capturing)
                    .ExecuteUpdateAsync(
                        u => u.SetProperty(s => s.State, (int)AdoptionSessionState.Failed)
                            .SetProperty(s => s.Failure, (int)reason)
                            .SetProperty(s => s.UpdatedAt, _timeProvider.GetUtcNow().UtcDateTime),
                        CancellationToken.None)
                    .ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            // A stopping server may have closed the database; GetSession settles the row later.
            _logger.LogWarning("Import session {SessionId} could not record its failure ({ExceptionType})", sessionId, ex.GetType().Name);
        }
    }

    private async Task<List<AdoptionPlanRecordDto>?> LoadRecordsAsync(Guid sessionId, CancellationToken cancellationToken)
    {
        var dbContext = await _dbProvider.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (dbContext.ConfigureAwait(false))
        {
            var sha = await dbContext.AdoptionSessions
                .AsNoTracking()
                .Where(s => s.Id.Equals(sessionId))
                .Select(s => new { s.PlanSha256 })
                .FirstOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false)
                ?? throw new AdoptionSessionNotFoundException();
            if (sha.PlanSha256 is null)
            {
                return null;
            }

            var cached = _recordCache;
            if (cached is { } hit && hit.SessionId.Equals(sessionId) && hit.Sha256 == sha.PlanSha256)
            {
                return hit.Records;
            }

            var plan = await dbContext.AdoptionSessions
                .AsNoTracking()
                .Where(s => s.Id.Equals(sessionId))
                .Select(s => s.Plan)
                .FirstOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);
            if (plan is null)
            {
                return null;
            }

            var records = Decompress<List<AdoptionPlanRecordDto>>(plan);
            _recordCache = (sessionId, sha.PlanSha256, records);
            return records;
        }
    }

    private static async Task<AdoptionSession?> LoadLightAsync(TesserafinDbContext dbContext, Guid sessionId, CancellationToken cancellationToken)
        => await dbContext.AdoptionSessions
            .AsNoTracking()
            .Where(s => s.Id.Equals(sessionId))
            .Select(s => new AdoptionSession
            {
                Id = s.Id,
                CreatedByUserId = s.CreatedByUserId,
                CreatedAt = s.CreatedAt,
                UpdatedAt = s.UpdatedAt,
                State = s.State,
                Failure = s.Failure,
                Source = s.Source,
                SourceUrl = s.SourceUrl,
                SourceServerId = s.SourceServerId,
                SourceServerName = s.SourceServerName,
                SourceVersion = s.SourceVersion,
                ItemCount = s.ItemCount,
                Summary = s.Summary,
                Mapping = s.Mapping,
                PlanSha256 = s.PlanSha256
            })
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

    private AdoptionSessionState? GetRunning(Guid sessionId)
        => _running.TryGetValue(sessionId, out var operation) ? operation.State : null;

    /// <summary>
    /// Takes the only place there is for an operation.
    /// </summary>
    private CancellationTokenSource Begin(Guid sessionId, AdoptionSessionState state)
    {
        lock (_startLock)
        {
            if (!_running.IsEmpty)
            {
                throw new AdoptionRequestException("import-busy") { IsConflict = true };
            }

            var stop = CancellationTokenSource.CreateLinkedTokenSource(_stopping);
            _running[sessionId] = (state, stop);
            return stop;
        }
    }

    private void End(Guid sessionId, CancellationTokenSource stop)
    {
        _running.TryRemove(sessionId, out _);
        stop.Dispose();
    }

    /// <summary>
    /// Completes what is stored with what runs.
    /// </summary>
    /// <param name="session">The session as it is stored.</param>
    /// <param name="before">What ran for it before it was read: that may have ended since.</param>
    /// <returns>The same session.</returns>
    private AdoptionSession Settle(AdoptionSession session, AdoptionSessionState? before)
    {
        if ((before ?? GetRunning(session.Id)) is { } running)
        {
            // The outcome is stored a moment before the end, and nothing else can start until then.
            session.State = (int)running;
            return session;
        }

        switch ((AdoptionSessionState)session.State)
        {
            case AdoptionSessionState.Capturing:
                session.State = (int)AdoptionSessionState.Failed;
                session.Failure = (int)AdoptionFailureReason.Interrupted;
                break;
            case AdoptionSessionState.Applying:
                session.State = (int)AdoptionSessionState.ApplyInterrupted;
                break;
            case AdoptionSessionState.RollingBack:
                session.State = (int)AdoptionSessionState.RollbackInterrupted;
                break;
        }

        return session;
    }

    private static AdoptionSessionDto ToDto(AdoptionSession session)
    {
        var summary = session.Summary is null ? null : JsonSerializer.Deserialize<AdoptionSessionSummary>(session.Summary, _storage);
        return new AdoptionSessionDto
        {
            Id = session.Id,
            State = (AdoptionSessionState)session.State,
            Failure = session.Failure is { } f ? (AdoptionFailureReason)f : null,
            CreatedAt = DateTime.SpecifyKind(session.CreatedAt, DateTimeKind.Utc),
            Source = (AdoptionSource)session.Source,
            SourceUrl = session.SourceUrl,
            SourceServerName = session.SourceServerName,
            SourceVersion = session.SourceVersion,
            ItemCount = session.ItemCount,
            SourceUsers = summary?.Users ?? [],
            SourceLibraries = summary?.Libraries ?? [],
            SuggestedMapping = summary?.SuggestedMapping,
            Mapping = session.Mapping is null ? null : JsonSerializer.Deserialize<AdoptionMappingDto>(session.Mapping, _storage),
            PlanSha256 = session.PlanSha256
        };
    }
}
