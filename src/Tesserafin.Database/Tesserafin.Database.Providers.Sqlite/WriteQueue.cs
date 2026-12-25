using System;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;

namespace Tesserafin.Database.Providers.Sqlite;

/// <summary>
/// Lets one connection of the server write at a time, in order of arrival. Reads never wait (WAL).
/// </summary>
/// <remarks>
/// SQLite has a single writer. Without a queue, its driver sleeps 150 ms each time it finds the database
/// busy: two threads that save items then spend most of their time asleep.
/// <para>
/// A turn lasts one transaction, or one statement outside a transaction. Work that holds a transaction must
/// not write through a second context: it would wait for itself, and fail after the command timeout.
/// </para>
/// </remarks>
[SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable", Justification = "A SemaphoreSlim whose wait handle is never read holds nothing to release.")]
internal sealed class WriteQueue
{
    /// <summary>The turns of the running transactions.</summary>
    private static readonly ConditionalWeakTable<DbTransaction, Turn> _turns = new();

    private readonly SemaphoreSlim _free = new(1, 1);
    private readonly TimeSpan _timeout;

    /// <summary>
    /// Initializes a new instance of the <see cref="WriteQueue"/> class.
    /// </summary>
    /// <param name="timeout">How long a write waits for its turn before it fails.</param>
    public WriteQueue(TimeSpan timeout)
    {
        _timeout = timeout;
    }

    /// <summary>Makes the contexts of these options write through this queue.</summary>
    /// <param name="options">The options.</param>
    public void AddTo(DbContextOptionsBuilder options)
        => options
            .AddInterceptors(new TransactionInterceptor(this), new StatementInterceptor(this))
            .ReplaceService<IRelationalTransactionFactory, TransactionFactory>();

    private Turn Wait()
        => _free.Wait(_timeout) ? new Turn(_free) : throw TimedOut();

    private async Task<Turn> WaitAsync(CancellationToken cancellationToken)
        => await _free.WaitAsync(_timeout, cancellationToken).ConfigureAwait(false) ? new Turn(_free) : throw TimedOut();

    private TimeoutException TimedOut()
        => new($"Another write has held the database for {_timeout.TotalSeconds:0} seconds.");

    /// <summary>The right to write. It ends once, however often it is disposed.</summary>
    private sealed class Turn(SemaphoreSlim free) : IDisposable
    {
        private int _ended;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _ended, 1) == 0)
            {
                free.Release();
            }
        }
    }

    /// <summary>Waits for a turn before a transaction begins.</summary>
    private sealed class TransactionInterceptor(WriteQueue queue) : DbTransactionInterceptor
    {
        public override InterceptionResult<DbTransaction> TransactionStarting(DbConnection connection, TransactionStartingEventData eventData, InterceptionResult<DbTransaction> result)
        {
            var turn = queue.Wait();
            try
            {
                var transaction = connection.BeginTransaction(eventData.IsolationLevel);
                _turns.Add(transaction, turn);
                return InterceptionResult<DbTransaction>.SuppressWithResult(transaction);
            }
            catch
            {
                turn.Dispose();
                throw;
            }
        }

        public override async ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(DbConnection connection, TransactionStartingEventData eventData, InterceptionResult<DbTransaction> result, CancellationToken cancellationToken = default)
        {
            var turn = await queue.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var transaction = await connection.BeginTransactionAsync(eventData.IsolationLevel, cancellationToken).ConfigureAwait(false);
                _turns.Add(transaction, turn);
                return InterceptionResult<DbTransaction>.SuppressWithResult(transaction);
            }
            catch
            {
                turn.Dispose();
                throw;
            }
        }
    }

    /// <summary>Waits for a turn before a statement that is not part of a transaction.</summary>
    private sealed class StatementInterceptor(WriteQueue queue) : DbCommandInterceptor
    {
        public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
        {
            if (command.Transaction is not null)
            {
                return result;
            }

            using var turn = queue.Wait();
            return InterceptionResult<int>.SuppressWithResult(command.ExecuteNonQuery());
        }

        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (command.Transaction is not null)
            {
                return result;
            }

            using var turn = await queue.WaitAsync(cancellationToken).ConfigureAwait(false);
            return InterceptionResult<int>.SuppressWithResult(await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false));
        }
    }

    /// <summary>Creates the transactions that give their turn back.</summary>
    private sealed class TransactionFactory(RelationalTransactionFactoryDependencies dependencies) : RelationalTransactionFactory(dependencies)
    {
        public override RelationalTransaction Create(IRelationalConnection connection, DbTransaction transaction, Guid transactionId, IDiagnosticsLogger<DbLoggerCategory.Database.Transaction> logger, bool transactionOwned)
            => _turns.TryGetValue(transaction, out var turn)
                ? new QueuedTransaction(turn, connection, transaction, transactionId, logger, transactionOwned, Dependencies.SqlGenerationHelper)
                : base.Create(connection, transaction, transactionId, logger, transactionOwned);
    }

    /// <summary>A transaction that gives its turn back when it ends: committed, rolled back or only disposed.</summary>
    private sealed class QueuedTransaction(
        Turn turn,
        IRelationalConnection connection,
        DbTransaction transaction,
        Guid transactionId,
        IDiagnosticsLogger<DbLoggerCategory.Database.Transaction> logger,
        bool transactionOwned,
        ISqlGenerationHelper sqlGenerationHelper)
        : RelationalTransaction(connection, transaction, transactionId, logger, transactionOwned, sqlGenerationHelper)
    {
        public override void Commit()
        {
            base.Commit();
            turn.Dispose();
        }

        public override async Task CommitAsync(CancellationToken cancellationToken = default)
        {
            await base.CommitAsync(cancellationToken).ConfigureAwait(false);
            turn.Dispose();
        }

        public override void Rollback()
        {
            base.Rollback();
            turn.Dispose();
        }

        public override async Task RollbackAsync(CancellationToken cancellationToken = default)
        {
            await base.RollbackAsync(cancellationToken).ConfigureAwait(false);
            turn.Dispose();
        }

        public override void Dispose()
        {
            try
            {
                base.Dispose();
            }
            finally
            {
                turn.Dispose();
            }
        }

        public override async ValueTask DisposeAsync()
        {
            try
            {
                await base.DisposeAsync().ConfigureAwait(false);
            }
            finally
            {
                turn.Dispose();
            }
        }
    }
}
