using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Tesserafin.Controller.Adoption;
using Tesserafin.Data.Entities;
using Tesserafin.Database.Implementations;
using Tesserafin.Model.Adoption;

namespace Tesserafin.Adoption;

/// <summary>
/// Apply, rollback and the final report (RFC-0010 S4).
/// </summary>
/// <remarks>
/// <para>Only records in category <see cref="AdoptionRecordCategory.Import"/> are written, each by a
/// compare-and-write with its journal row in the same transaction (<see cref="AdoptionWriter"/>). A
/// resumed apply skips what is journaled, so running it again neither duplicates nor overwrites.</para>
/// <para>The passwords of new accounts live only in the closure of the running apply. They set the
/// accounts' passwords and are never stored, logged or reported.</para>
/// </remarks>
public sealed partial class JellyfinAdoptionService
{
    /// <summary>
    /// The shortest password a new account accepts.
    /// </summary>
    public const int MinimumPasswordLength = 8;

    private const int WriteBatch = 200;

    private static readonly int[] HoldsChanges =
    [
        (int)AdoptionSessionState.Applying,
        (int)AdoptionSessionState.Applied,
        (int)AdoptionSessionState.ApplyInterrupted,
        (int)AdoptionSessionState.RollingBack,
        (int)AdoptionSessionState.RollbackInterrupted
    ];

    private static readonly int[] CanApply = [(int)AdoptionSessionState.Planned, (int)AdoptionSessionState.ApplyInterrupted];

    private static readonly int[] CanRollback =
    [
        (int)AdoptionSessionState.Applied,
        (int)AdoptionSessionState.ApplyInterrupted,
        (int)AdoptionSessionState.RollbackInterrupted
    ];

    /// <inheritdoc/>
    public async Task<AdoptionSessionDto> ApplyAsync(Guid sessionId, AdoptionApplyDto request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        AdoptionPlanDto plan;
        List<AdoptionPlanRecordDto> records;
        HashSet<string> created;
        var dbContext = await _dbProvider.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (dbContext.ConfigureAwait(false))
        {
            var session = await dbContext.AdoptionSessions
                .AsNoTracking()
                .Where(s => s.Id.Equals(sessionId))
                .Select(s => new { s.State, s.PlanSha256, s.PlanSummary })
                .FirstOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false)
                ?? throw new AdoptionSessionNotFoundException();
            var state = session.State == (int)AdoptionSessionState.Applying && !_running.ContainsKey(sessionId)
                ? (int)AdoptionSessionState.ApplyInterrupted
                : session.State;
            if (!CanApply.Contains(state) || session.PlanSummary is null)
            {
                throw new AdoptionRequestException("session-not-planned") { IsConflict = true };
            }

            if (!string.Equals(session.PlanSha256, request.PlanSha256, StringComparison.Ordinal))
            {
                throw new AdoptionRequestException("plan-changed") { IsConflict = true };
            }

            plan = JsonSerializer.Deserialize<AdoptionPlanDto>(session.PlanSummary, _storage) ?? throw new InvalidOperationException("Empty plan summary.");
            created = (await dbContext.AdoptionCreatedAccounts
                    .AsNoTracking()
                    .Where(a => a.SessionId.Equals(sessionId) && a.UserId.HasValue)
                    .Select(a => a.SourceUserId)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false))
                .ToHashSet(StringComparer.Ordinal);
        }

        var newAccounts = ValidateNewAccounts(plan, created, request.NewAccounts);
        records = await LoadRecordsAsync(sessionId, cancellationToken).ConfigureAwait(false) ?? [];

        return await StartOperationAsync(
                sessionId,
                CanApply,
                AdoptionSessionState.Applying,
                cts => ApplyRunAsync(sessionId, plan, records, newAccounts, cts),
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async Task<AdoptionSessionDto> RollbackAsync(Guid sessionId, CancellationToken cancellationToken)
        => await StartOperationAsync(
                sessionId,
                CanRollback,
                AdoptionSessionState.RollingBack,
                cts => RollbackRunAsync(sessionId, cts),
                cancellationToken)
            .ConfigureAwait(false);

    /// <inheritdoc/>
    public async Task<AdoptionReportDto?> GetReportAsync(Guid sessionId, CancellationToken cancellationToken)
    {
        AdoptionSessionDto session = await GetSessionAsync(sessionId, cancellationToken).ConfigureAwait(false)
            ?? throw new AdoptionSessionNotFoundException();
        if (!HoldsChanges.Contains((int)session.State) && session.State != AdoptionSessionState.RolledBack)
        {
            return null;
        }

        var records = await LoadRecordsAsync(sessionId, cancellationToken).ConfigureAwait(false) ?? [];
        records = await WithOutcomesAsync(sessionId, records, cancellationToken).ConfigureAwait(false);

        var dbContext = await _dbProvider.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (dbContext.ConfigureAwait(false))
        {
            var row = await dbContext.AdoptionSessions
                .AsNoTracking()
                .Where(s => s.Id.Equals(sessionId))
                .Select(s => new { s.PlanSummary, s.AppliedPlanSha256, s.PlanSha256, s.AppliedAt, s.RolledBackAt })
                .FirstAsync(cancellationToken)
                .ConfigureAwait(false);
            var plan = JsonSerializer.Deserialize<AdoptionPlanDto>(row.PlanSummary!, _storage)!;
            var accounts = await dbContext.AdoptionCreatedAccounts
                .AsNoTracking()
                .Where(a => a.SessionId.Equals(sessionId))
                .ToDictionaryAsync(a => a.SourceUserId, StringComparer.Ordinal, cancellationToken)
                .ConfigureAwait(false);
            var byUser = records.ToLookup(r => r.SourceUserId, StringComparer.Ordinal);

            return new AdoptionReportDto
            {
                SessionId = sessionId,
                State = session.State,
                PlanSha256 = row.AppliedPlanSha256 ?? row.PlanSha256 ?? string.Empty,
                AppliedAt = row.AppliedAt is { } applied ? DateTime.SpecifyKind(applied, DateTimeKind.Utc) : null,
                RolledBackAt = row.RolledBackAt is { } rolled ? DateTime.SpecifyKind(rolled, DateTimeKind.Utc) : null,
                Accounts = plan.Accounts.Select(a =>
                {
                    var mine = byUser[a.SourceUserId].ToList();
                    accounts.TryGetValue(a.SourceUserId, out var createdAccount);
                    return new AdoptionReportAccountDto
                    {
                        SourceUserId = a.SourceUserId,
                        SourceName = a.SourceName,
                        Action = a.Action,
                        TargetUserId = createdAccount?.UserId ?? a.TargetUserId,
                        AccountCreated = createdAccount?.UserId is not null,
                        AccountRollback = createdAccount?.RollbackOutcome is { } r ? (AdoptionRollbackOutcome)r : null,
                        Imported = mine.Count(r => r.ApplyOutcome == AdoptionApplyOutcome.Imported),
                        Ignored = mine.Count(r => r.Category == AdoptionRecordCategory.Ignored),
                        Conflict = mine.Count(r => r.Category == AdoptionRecordCategory.Conflict),
                        Unmatched = mine.Count(r => r.Category == AdoptionRecordCategory.Unmatched),
                        RolledBack = mine.Count(r => r.RollbackOutcome == AdoptionRollbackOutcome.Restored),
                        ChangedSinceImport = mine.Count(r => r.RollbackOutcome == AdoptionRollbackOutcome.ChangedSinceImport)
                    };
                }).ToList()
            };
        }
    }

    /// <summary>
    /// Checks the new accounts the apply needs: exactly the plan's accounts to create that do not
    /// exist yet, each with its own password and known libraries.
    /// </summary>
    /// <param name="plan">The reviewed plan.</param>
    /// <param name="alreadyCreated">The Jellyfin accounts whose Tesserafin account this session already created.</param>
    /// <param name="newAccounts">The new accounts given.</param>
    /// <returns>The new accounts by Jellyfin account id.</returns>
    internal Dictionary<string, AdoptionNewAccountDto> ValidateNewAccounts(
        AdoptionPlanDto plan,
        IReadOnlySet<string> alreadyCreated,
        IReadOnlyList<AdoptionNewAccountDto>? newAccounts)
    {
        newAccounts ??= [];
        var needed = plan.Accounts
            .Where(a => a.Action == AdoptionUserAction.Create && !alreadyCreated.Contains(a.SourceUserId))
            .ToDictionary(a => a.SourceUserId, StringComparer.Ordinal);
        var given = new Dictionary<string, AdoptionNewAccountDto>(StringComparer.Ordinal);
        foreach (var account in newAccounts)
        {
            if (account?.SourceUserId is null || !needed.ContainsKey(account.SourceUserId) || !given.TryAdd(account.SourceUserId, account))
            {
                throw new AdoptionRequestException("new-account-unexpected");
            }
        }

        if (given.Count != needed.Count)
        {
            throw new AdoptionRequestException("new-account-missing");
        }

        var libraries = _libraryStructure.GetVirtualFolders()
            .Select(f => Guid.TryParse(f.ItemId, out var id) ? id : Guid.Empty)
            .Where(id => !id.Equals(Guid.Empty))
            .ToHashSet();
        var passwords = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (sourceUserId, account) in given)
        {
            var name = needed[sourceUserId].NewAccountName ?? string.Empty;
            if (string.IsNullOrEmpty(account.Password)
                || account.Password.Length < MinimumPasswordLength
                || string.Equals(account.Password, name, StringComparison.OrdinalIgnoreCase))
            {
                throw new AdoptionRequestException("new-account-password-weak");
            }

            if (!passwords.Add(account.Password))
            {
                throw new AdoptionRequestException("new-account-password-shared");
            }

            if ((account.LibraryIds ?? []).Any(id => !libraries.Contains(id)))
            {
                throw new AdoptionRequestException("new-account-library-unknown");
            }
        }

        return given;
    }

    private async Task<AdoptionSessionDto> StartOperationAsync(
        Guid sessionId,
        int[] allowedStates,
        AdoptionSessionState running,
        Func<CancellationTokenSource, Task> run,
        CancellationToken cancellationToken)
    {
        lock (_startLock)
        {
            if (_starting || !_running.IsEmpty)
            {
                throw new AdoptionRequestException("import-busy") { IsConflict = true };
            }

            _starting = true;
        }

        try
        {
            var dbContext = await _dbProvider.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await using (dbContext.ConfigureAwait(false))
            {
                // Nothing runs (checked above), so a stored Applying or RollingBack is an interrupted one.
                var settled = allowedStates.Concat(running == AdoptionSessionState.Applying
                    ? [(int)AdoptionSessionState.Applying]
                    : [(int)AdoptionSessionState.RollingBack]).ToArray();
                var moved = await dbContext.AdoptionSessions
                    .Where(s => s.Id.Equals(sessionId) && settled.Contains(s.State))
                    .ExecuteUpdateAsync(
                        u => u.SetProperty(s => s.State, (int)running)
                            .SetProperty(s => s.UpdatedAt, _timeProvider.GetUtcNow().UtcDateTime),
                        cancellationToken)
                    .ConfigureAwait(false);
                if (moved == 0)
                {
                    if (!await dbContext.AdoptionSessions.AnyAsync(s => s.Id.Equals(sessionId), cancellationToken).ConfigureAwait(false))
                    {
                        throw new AdoptionSessionNotFoundException();
                    }

                    throw new AdoptionRequestException(running == AdoptionSessionState.Applying ? "session-not-planned" : "session-not-applied") { IsConflict = true };
                }
            }

            // Owned by the operation, which disposes it when it ends.
            var cts = CancellationTokenSource.CreateLinkedTokenSource(_stopping);
            _running[sessionId] = cts;
            _ = Task.Run(() => run(cts), CancellationToken.None);
        }
        finally
        {
            lock (_startLock)
            {
                _starting = false;
            }
        }

        return await GetSessionAsync(sessionId, cancellationToken).ConfigureAwait(false) ?? throw new AdoptionSessionNotFoundException();
    }

    private async Task ApplyRunAsync(
        Guid sessionId,
        AdoptionPlanDto plan,
        List<AdoptionPlanRecordDto> records,
        Dictionary<string, AdoptionNewAccountDto> newAccounts,
        CancellationTokenSource cts)
    {
        var finished = false;
        try
        {
            var token = cts.Token;
            var users = new Dictionary<string, Guid?>(StringComparer.Ordinal);
            foreach (var account in plan.Accounts)
            {
                users[account.SourceUserId] = account.Action switch
                {
                    AdoptionUserAction.Map when account.TargetUserId is { } id && _userManager.GetUserById(id) is not null => id,
                    AdoptionUserAction.Create => await EnsureAccountAsync(sessionId, account, newAccounts.GetValueOrDefault(account.SourceUserId), token).ConfigureAwait(false),
                    _ => null
                };
            }

            HashSet<(string, string)> journaled;
            var dbContext = await _dbProvider.CreateDbContextAsync(token).ConfigureAwait(false);
            await using (dbContext.ConfigureAwait(false))
            {
                journaled = (await dbContext.AdoptionJournal
                        .AsNoTracking()
                        .Where(j => j.SessionId.Equals(sessionId))
                        .Select(j => new { j.SourceUserId, j.SourceItemId })
                        .ToListAsync(token)
                        .ConfigureAwait(false))
                    .Select(j => (j.SourceUserId, j.SourceItemId))
                    .ToHashSet();
            }

            var pending = records
                .Where(r => r.Category == AdoptionRecordCategory.Import && !journaled.Contains((r.SourceUserId, r.SourceItemId)))
                .ToList();
            foreach (var chunk in pending.Chunk(WriteBatch))
            {
                token.ThrowIfCancellationRequested();
                var items = _target.GetBaseItems(chunk.Where(r => r.TargetItemId.HasValue).Select(r => r.TargetItemId!.Value).ToList());
                var batch = chunk
                    .Select(r => new AdoptionPendingRecord(
                        r,
                        users.GetValueOrDefault(r.SourceUserId),
                        r.TargetItemId is { } itemId ? items.GetValueOrDefault(itemId) : null))
                    .ToList();
                var batchContext = await _dbProvider.CreateDbContextAsync(token).ConfigureAwait(false);
                IReadOnlyList<AdoptionApplyOutcome> outcomes;
                await using (batchContext.ConfigureAwait(false))
                {
                    outcomes = await AdoptionWriter.ApplyBatchAsync(batchContext, sessionId, batch, _timeProvider.GetUtcNow().UtcDateTime, token).ConfigureAwait(false);
                }

                for (var i = 0; i < batch.Count; i++)
                {
                    if (outcomes[i] == AdoptionApplyOutcome.Imported)
                    {
                        _userDataManager.ForgetCachedUserData(batch[i].UserId!.Value, batch[i].Item!);
                    }
                }
            }

            await FinishAsync(sessionId, AdoptionSessionState.Applying, AdoptionSessionState.Applied, plan.Sha256).ConfigureAwait(false);
            finished = true;
            _logger.LogInformation("Jellyfin import session {SessionId} applied", sessionId);
        }
        catch (OperationCanceledException)
        {
            // Server stopping: the session settles to ApplyInterrupted.
        }
        catch (Exception ex)
        {
            // Log the type only: a message could quote source data.
            _logger.LogError("Jellyfin import session {SessionId} apply stopped unexpectedly ({ExceptionType})", sessionId, ex.GetType().Name);
        }
        finally
        {
            if (!finished)
            {
                await FinishAsync(sessionId, AdoptionSessionState.Applying, AdoptionSessionState.ApplyInterrupted, null).ConfigureAwait(false);
            }

            _running.TryRemove(sessionId, out _);
            cts.Dispose();
        }
    }

    private async Task RollbackRunAsync(Guid sessionId, CancellationTokenSource cts)
    {
        var finished = false;
        try
        {
            var token = cts.Token;
            List<long> ids;
            var dbContext = await _dbProvider.CreateDbContextAsync(token).ConfigureAwait(false);
            await using (dbContext.ConfigureAwait(false))
            {
                ids = await dbContext.AdoptionJournal
                    .AsNoTracking()
                    .Where(j => j.SessionId.Equals(sessionId) && j.Outcome == (int)AdoptionApplyOutcome.Imported && j.RollbackOutcome == null)
                    .OrderBy(j => j.Id)
                    .Select(j => j.Id)
                    .ToListAsync(token)
                    .ConfigureAwait(false);
            }

            foreach (var chunk in ids.Chunk(WriteBatch))
            {
                token.ThrowIfCancellationRequested();
                var batchContext = await _dbProvider.CreateDbContextAsync(token).ConfigureAwait(false);
                IReadOnlyList<(AdoptionJournalRecord Row, AdoptionRollbackOutcome Outcome)> handled;
                await using (batchContext.ConfigureAwait(false))
                {
                    handled = await AdoptionWriter.RollbackBatchAsync(batchContext, chunk, _timeProvider.GetUtcNow().UtcDateTime, token).ConfigureAwait(false);
                }

                var items = _target.GetBaseItems(handled.Select(h => h.Row.ItemId).ToList());
                foreach (var (row, _) in handled)
                {
                    if (row.UserId is { } userId && items.TryGetValue(row.ItemId, out var item))
                    {
                        _userDataManager.ForgetCachedUserData(userId, item);
                    }
                }
            }

            await RollbackAccountsAsync(sessionId, token).ConfigureAwait(false);
            await FinishAsync(sessionId, AdoptionSessionState.RollingBack, AdoptionSessionState.RolledBack, null).ConfigureAwait(false);
            finished = true;
            _logger.LogInformation("Jellyfin import session {SessionId} rolled back", sessionId);
        }
        catch (OperationCanceledException)
        {
            // Server stopping: the session settles to RollbackInterrupted.
        }
        catch (Exception ex)
        {
            _logger.LogError("Jellyfin import session {SessionId} rollback stopped unexpectedly ({ExceptionType})", sessionId, ex.GetType().Name);
        }
        finally
        {
            if (!finished)
            {
                await FinishAsync(sessionId, AdoptionSessionState.RollingBack, AdoptionSessionState.RollbackInterrupted, null).ConfigureAwait(false);
            }

            _running.TryRemove(sessionId, out _);
            cts.Dispose();
        }
    }

    /// <summary>
    /// Creates the account a Jellyfin account maps to, or finds the one this session already created.
    /// </summary>
    /// <remarks>
    /// The intent row is written before the account. After a restart between the two, an account
    /// with that name that was never used is taken as this session's own; any other is left alone.
    /// The account is disabled until its password and libraries are set, and is never an administrator.
    /// </remarks>
    private async Task<Guid?> EnsureAccountAsync(Guid sessionId, AdoptionPlanAccountDto account, AdoptionNewAccountDto? input, CancellationToken cancellationToken)
    {
        var name = account.NewAccountName ?? string.Empty;
        AdoptionCreatedAccount? row;
        var dbContext = await _dbProvider.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (dbContext.ConfigureAwait(false))
        {
            row = await dbContext.AdoptionCreatedAccounts
                .FirstOrDefaultAsync(a => a.SessionId.Equals(sessionId) && a.SourceUserId == account.SourceUserId, cancellationToken)
                .ConfigureAwait(false);
            if (row?.UserId is { } existingId)
            {
                return _userManager.GetUserById(existingId) is null ? null : existingId;
            }

            if (input is null)
            {
                return null;
            }

            var existing = _userManager.GetUserByName(name);
            if (existing is not null && (row is null || existing.LastLoginDate is not null || existing.LastActivityDate is not null))
            {
                // Someone else's account took the name since the plan.
                return null;
            }

            if (row is null)
            {
                row = new AdoptionCreatedAccount { SessionId = sessionId, SourceUserId = account.SourceUserId, Name = name };
                dbContext.AdoptionCreatedAccounts.Add(row);
                await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }

            Data.Entities.User user;
            try
            {
                user = existing ?? await _userManager.CreateUserAsync(name).ConfigureAwait(false);
            }
            catch (ArgumentException)
            {
                return null;
            }

            var policy = _userManager.GetUserDto(user).Policy;
            policy.IsAdministrator = false;
            policy.IsDisabled = true;
            policy.EnableAllFolders = false;
            policy.EnabledFolders = (input.LibraryIds ?? []).ToArray();
            await _userManager.UpdatePolicyAsync(user.Id, policy).ConfigureAwait(false);
            await _userManager.ChangePassword(user.Id, input.Password, mustUpdatePassword: true).ConfigureAwait(false);
            policy.IsDisabled = false;
            await _userManager.UpdatePolicyAsync(user.Id, policy).ConfigureAwait(false);

            row.UserId = user.Id;
            row.CreatedAt = _timeProvider.GetUtcNow().UtcDateTime;
            await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            _logger.LogInformation("Jellyfin import session {SessionId} created account {UserId}", sessionId, user.Id);
            return user.Id;
        }
    }

    /// <summary>
    /// Deletes the accounts this session created, unless they were used since.
    /// </summary>
    private async Task RollbackAccountsAsync(Guid sessionId, CancellationToken cancellationToken)
    {
        var dbContext = await _dbProvider.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (dbContext.ConfigureAwait(false))
        {
            var accounts = await dbContext.AdoptionCreatedAccounts
                .Where(a => a.SessionId.Equals(sessionId) && a.UserId.HasValue && a.RollbackOutcome == null)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            foreach (var account in accounts)
            {
                var user = _userManager.GetUserById(account.UserId!.Value);
                var outcome = AdoptionRollbackOutcome.Restored;
                if (user is not null)
                {
                    if (user.LastLoginDate is null && user.LastActivityDate is null)
                    {
                        await _userManager.DeleteUserAsync(user.Id).ConfigureAwait(false);
                    }
                    else
                    {
                        outcome = AdoptionRollbackOutcome.ChangedSinceImport;
                    }
                }

                account.RollbackOutcome = (int)outcome;
                await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private async Task FinishAsync(Guid sessionId, AdoptionSessionState from, AdoptionSessionState to, string? appliedSha)
    {
        try
        {
            var now = _timeProvider.GetUtcNow().UtcDateTime;
            var dbContext = await _dbProvider.CreateDbContextAsync(CancellationToken.None).ConfigureAwait(false);
            await using (dbContext.ConfigureAwait(false))
            {
                await dbContext.AdoptionSessions
                    .Where(s => s.Id.Equals(sessionId) && s.State == (int)from)
                    .ExecuteUpdateAsync(
                        u => u.SetProperty(s => s.State, (int)to)
                            .SetProperty(s => s.UpdatedAt, now)
                            .SetProperty(s => s.AppliedPlanSha256, s => to == AdoptionSessionState.Applied ? appliedSha : s.AppliedPlanSha256)
                            .SetProperty(s => s.AppliedAt, s => to == AdoptionSessionState.Applied ? now : s.AppliedAt)
                            .SetProperty(s => s.RolledBackAt, s => to == AdoptionSessionState.RolledBack ? now : s.RolledBackAt),
                        CancellationToken.None)
                    .ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            // A stopping server may have closed the database; GetSession settles the row later.
            _logger.LogWarning("Jellyfin import session {SessionId} could not record its state ({ExceptionType})", sessionId, ex.GetType().Name);
        }
    }

    private async Task EnsureNoChangesAsync(Guid sessionId, CancellationToken cancellationToken)
    {
        var dbContext = await _dbProvider.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (dbContext.ConfigureAwait(false))
        {
            var holds = await dbContext.AdoptionSessions
                .AnyAsync(s => s.Id.Equals(sessionId) && HoldsChanges.Contains(s.State), cancellationToken)
                .ConfigureAwait(false);
            if (holds)
            {
                throw new AdoptionRequestException("session-has-changes") { IsConflict = true };
            }
        }
    }

    private async Task<List<AdoptionPlanRecordDto>> WithOutcomesAsync(Guid sessionId, List<AdoptionPlanRecordDto> records, CancellationToken cancellationToken)
    {
        Dictionary<(string, string), (int Outcome, int? Rollback)> journal;
        var dbContext = await _dbProvider.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (dbContext.ConfigureAwait(false))
        {
            journal = (await dbContext.AdoptionJournal
                    .AsNoTracking()
                    .Where(j => j.SessionId.Equals(sessionId))
                    .Select(j => new { j.SourceUserId, j.SourceItemId, j.Outcome, j.RollbackOutcome })
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false))
                .ToDictionary(j => (j.SourceUserId, j.SourceItemId), j => (j.Outcome, j.RollbackOutcome));
        }

        if (journal.Count == 0)
        {
            return records;
        }

        return records.Select(r =>
        {
            if (!journal.TryGetValue((r.SourceUserId, r.SourceItemId), out var entry))
            {
                return r;
            }

            var outcome = (AdoptionApplyOutcome)entry.Outcome;
            return new AdoptionPlanRecordDto
            {
                SourceUserId = r.SourceUserId,
                SourceItemId = r.SourceItemId,
                SourceItemName = r.SourceItemName,
                MappedPath = r.MappedPath,
                TargetItemId = r.TargetItemId,
                Status = r.Status,
                Category = outcome switch
                {
                    AdoptionApplyOutcome.Imported => AdoptionRecordCategory.Import,
                    AdoptionApplyOutcome.TargetChanged => AdoptionRecordCategory.Conflict,
                    _ => AdoptionRecordCategory.Unmatched
                },
                SourceState = r.SourceState,
                TargetState = r.TargetState,
                CandidateItemIds = r.CandidateItemIds,
                ApplyOutcome = outcome,
                RollbackOutcome = entry.Rollback is { } rollback ? (AdoptionRollbackOutcome)rollback : null
            };
        }).ToList();
    }

    private static async Task<int> CountProgressAsync(TesserafinDbContext dbContext, AdoptionSession session, CancellationToken cancellationToken)
    {
        var state = (AdoptionSessionState)session.State;
        if (state is AdoptionSessionState.Applying or AdoptionSessionState.Applied or AdoptionSessionState.ApplyInterrupted)
        {
            return await dbContext.AdoptionJournal.CountAsync(j => j.SessionId.Equals(session.Id), cancellationToken).ConfigureAwait(false);
        }

        if (state is AdoptionSessionState.RollingBack or AdoptionSessionState.RolledBack or AdoptionSessionState.RollbackInterrupted)
        {
            return await dbContext.AdoptionJournal.CountAsync(j => j.SessionId.Equals(session.Id) && j.RollbackOutcome != null, cancellationToken).ConfigureAwait(false);
        }

        return 0;
    }
}
