using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Tesserafin.Controller.Entities;
using Tesserafin.Data.Entities;
using Tesserafin.Database.Implementations;
using Tesserafin.Model.Adoption;

namespace Tesserafin.Adoption;

/// <summary>
/// Writes and undoes imported records. Each record is a compare-and-write: one conditional
/// statement per user data row, checked by the number of rows it changed, in the same transaction
/// as the record's journal row. A row that changed since the plan is never overwritten.
/// </summary>
internal static class AdoptionWriter
{
    private const string RecordSavepoint = "adoption_record";

    private static readonly JsonSerializerOptions _storage = new();

    private static readonly AdoptionUserStateDto _empty = new();

    /// <summary>
    /// Writes a batch of records and their journal rows in one transaction.
    /// </summary>
    /// <param name="dbContext">A fresh database context.</param>
    /// <param name="sessionId">The import session.</param>
    /// <param name="batch">The records, none of them journaled yet.</param>
    /// <param name="now">The time to record.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The outcome of each record.</returns>
    internal static async Task<IReadOnlyList<AdoptionApplyOutcome>> ApplyBatchAsync(
        TesserafinDbContext dbContext,
        Guid sessionId,
        IReadOnlyList<AdoptionPendingRecord> batch,
        DateTime now,
        CancellationToken cancellationToken)
    {
        var outcomes = new List<AdoptionApplyOutcome>(batch.Count);
        var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await using (transaction.ConfigureAwait(false))
        {
            foreach (var pending in batch)
            {
                var after = pending.Record.SourceState ?? _empty;
                var outcome = AdoptionApplyOutcome.Imported;
                List<AdoptionWrittenKey>? written = null;
                if (pending.UserId is not { } userId)
                {
                    outcome = AdoptionApplyOutcome.AccountMissing;
                }
                else if (pending.Item is not { } item)
                {
                    outcome = AdoptionApplyOutcome.ItemMissing;
                }
                else
                {
                    await transaction.CreateSavepointAsync(RecordSavepoint, cancellationToken).ConfigureAwait(false);
                    written = await WriteRecordAsync(dbContext, userId, item, after, cancellationToken).ConfigureAwait(false);
                    if (written is null)
                    {
                        await transaction.RollbackToSavepointAsync(RecordSavepoint, cancellationToken).ConfigureAwait(false);
                        dbContext.ChangeTracker.Clear();
                        outcome = AdoptionApplyOutcome.TargetChanged;
                    }
                    else
                    {
                        await transaction.ReleaseSavepointAsync(RecordSavepoint, cancellationToken).ConfigureAwait(false);
                    }
                }

                dbContext.AdoptionJournal.Add(new AdoptionJournalRecord
                {
                    SessionId = sessionId,
                    SourceUserId = pending.Record.SourceUserId,
                    SourceItemId = pending.Record.SourceItemId,
                    UserId = pending.UserId,
                    ItemId = pending.Item?.Id ?? pending.Record.TargetItemId ?? Guid.Empty,
                    Keys = written is null ? null : JsonSerializer.Serialize(written, _storage),
                    Before = written is null ? null : JsonSerializer.Serialize(_empty, _storage),
                    After = written is null ? null : JsonSerializer.Serialize(after, _storage),
                    Outcome = (int)outcome,
                    AppliedAt = now
                });
                await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                outcomes.Add(outcome);
            }

            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }

        return outcomes;
    }

    /// <summary>
    /// Undoes a batch of imported journal rows in one transaction. A row is restored only where it
    /// still holds what the import wrote.
    /// </summary>
    /// <param name="dbContext">A fresh database context.</param>
    /// <param name="journalIds">Imported journal rows not rolled back yet.</param>
    /// <param name="now">The time to record.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The rows handled, with their outcome.</returns>
    internal static async Task<IReadOnlyList<(AdoptionJournalRecord Row, AdoptionRollbackOutcome Outcome)>> RollbackBatchAsync(
        TesserafinDbContext dbContext,
        IReadOnlyList<long> journalIds,
        DateTime now,
        CancellationToken cancellationToken)
    {
        var handled = new List<(AdoptionJournalRecord, AdoptionRollbackOutcome)>(journalIds.Count);
        var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await using (transaction.ConfigureAwait(false))
        {
            var rows = await dbContext.AdoptionJournal
                .Where(j => journalIds.Contains(j.Id) && j.RollbackOutcome == null)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            foreach (var row in rows)
            {
                var outcome = AdoptionRollbackOutcome.Restored;
                if (row.UserId is { } userId && row.Keys is not null && row.After is not null && row.Before is not null)
                {
                    var keys = JsonSerializer.Deserialize<List<AdoptionWrittenKey>>(row.Keys, _storage) ?? [];
                    var after = JsonSerializer.Deserialize<AdoptionUserStateDto>(row.After, _storage) ?? _empty;
                    var before = JsonSerializer.Deserialize<AdoptionUserStateDto>(row.Before, _storage) ?? _empty;
                    await transaction.CreateSavepointAsync(RecordSavepoint, cancellationToken).ConfigureAwait(false);
                    if (await RestoreRecordAsync(dbContext, userId, row.ItemId, keys, before, after, cancellationToken).ConfigureAwait(false))
                    {
                        await transaction.ReleaseSavepointAsync(RecordSavepoint, cancellationToken).ConfigureAwait(false);
                    }
                    else
                    {
                        await transaction.RollbackToSavepointAsync(RecordSavepoint, cancellationToken).ConfigureAwait(false);
                        outcome = AdoptionRollbackOutcome.ChangedSinceImport;
                    }
                }

                await dbContext.AdoptionJournal
                    .Where(j => j.Id == row.Id && j.RollbackOutcome == null)
                    .ExecuteUpdateAsync(
                        u => u.SetProperty(j => j.RollbackOutcome, (int)outcome).SetProperty(j => j.RolledBackAt, now),
                        cancellationToken)
                    .ConfigureAwait(false);
                handled.Add((row, outcome));
            }

            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }

        return handled;
    }

    /// <summary>
    /// Writes one record's state to every user data row of the item, each only if it is still empty.
    /// </summary>
    /// <returns>The rows written, or <c>null</c> when one of them was not empty: the caller undoes the others.</returns>
    private static async Task<List<AdoptionWrittenKey>?> WriteRecordAsync(
        TesserafinDbContext dbContext,
        Guid userId,
        BaseItem item,
        AdoptionUserStateDto after,
        CancellationToken cancellationToken)
    {
        var written = new List<AdoptionWrittenKey>();
        foreach (var key in item.GetUserDataKeys())
        {
            var updated = await dbContext.UserData
                .Where(Holds(item.Id, userId, key, _empty))
                .ExecuteUpdateAsync(
                    u => u.SetProperty(d => d.Played, after.Played)
                        .SetProperty(d => d.PlayCount, after.PlayCount)
                        .SetProperty(d => d.IsFavorite, after.IsFavorite)
                        .SetProperty(d => d.PlaybackPositionTicks, after.PlaybackPositionTicks)
                        .SetProperty(d => d.LastPlayedDate, after.LastPlayedDate),
                    cancellationToken)
                .ConfigureAwait(false);
            if (updated == 1)
            {
                written.Add(new AdoptionWrittenKey(key, true));
                continue;
            }

            // No empty row: insert one. A row that exists (not empty, or written meanwhile) makes the
            // insert fail on the primary key, which is the same refusal.
            var exists = await dbContext.UserData
                .AnyAsync(d => d.ItemId.Equals(item.Id) && d.UserId.Equals(userId) && d.CustomDataKey == key, cancellationToken)
                .ConfigureAwait(false);
            if (exists)
            {
                return null;
            }

            dbContext.UserData.Add(new UserData
            {
                ItemId = item.Id,
                Item = null,
                UserId = userId,
                User = null,
                CustomDataKey = key,
                Played = after.Played,
                PlayCount = after.PlayCount,
                IsFavorite = after.IsFavorite,
                PlaybackPositionTicks = after.PlaybackPositionTicks,
                LastPlayedDate = after.LastPlayedDate
            });
            try
            {
                await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (DbUpdateException)
            {
                return null;
            }

            written.Add(new AdoptionWrittenKey(key, false));
        }

        return written;
    }

    /// <summary>
    /// Restores one record's rows, each only if it still holds what the import wrote. A row the
    /// import created is deleted when nothing else was stored on it since.
    /// </summary>
    /// <returns><c>false</c> when a row changed since the import: the caller undoes the others.</returns>
    private static async Task<bool> RestoreRecordAsync(
        TesserafinDbContext dbContext,
        Guid userId,
        Guid itemId,
        IReadOnlyList<AdoptionWrittenKey> keys,
        AdoptionUserStateDto before,
        AdoptionUserStateDto after,
        CancellationToken cancellationToken)
    {
        foreach (var written in keys)
        {
            var key = written.Key;
            if (!written.Existed)
            {
                var deleted = await dbContext.UserData
                    .Where(Holds(itemId, userId, key, after))
                    .Where(d => d.Rating == null && d.Likes == null && d.AudioStreamIndex == null && d.SubtitleStreamIndex == null
                        && !d.IsInWatchlist && d.ResumeDismissedAt == null && d.RetentionDate == null)
                    .ExecuteDeleteAsync(cancellationToken)
                    .ConfigureAwait(false);
                if (deleted == 1)
                {
                    continue;
                }
            }

            var restored = await dbContext.UserData
                .Where(Holds(itemId, userId, key, after))
                .ExecuteUpdateAsync(
                    u => u.SetProperty(d => d.Played, before.Played)
                        .SetProperty(d => d.PlayCount, before.PlayCount)
                        .SetProperty(d => d.IsFavorite, before.IsFavorite)
                        .SetProperty(d => d.PlaybackPositionTicks, before.PlaybackPositionTicks)
                        .SetProperty(d => d.LastPlayedDate, before.LastPlayedDate),
                    cancellationToken)
                .ConfigureAwait(false);
            if (restored != 1)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// The row of this user, item and key, holding exactly these five fields.
    /// </summary>
    private static Expression<Func<UserData, bool>> Holds(Guid itemId, Guid userId, string key, AdoptionUserStateDto state)
    {
        var played = state.Played;
        var playCount = state.PlayCount;
        var favorite = state.IsFavorite;
        var position = state.PlaybackPositionTicks;
        var lastPlayed = state.LastPlayedDate;
        return d => d.ItemId.Equals(itemId) && d.UserId.Equals(userId) && d.CustomDataKey == key
            && d.Played == played && d.PlayCount == playCount && d.IsFavorite == favorite
            && d.PlaybackPositionTicks == position && d.LastPlayedDate == lastPlayed;
    }
}
