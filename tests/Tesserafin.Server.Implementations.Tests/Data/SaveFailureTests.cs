using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Tesserafin.Data.Entities;
using Tesserafin.Database.Implementations;
using Tesserafin.Database.Implementations.DbConfiguration;
using Tesserafin.Database.Providers.Sqlite;
using Xunit;

namespace Tesserafin.Server.Implementations.Tests.Data;

/// <summary>
/// A save that fails inside an explicit transaction, after a statement that already ran, against a
/// migrated SQLite file configured by the production provider. The shape is the one of the
/// repositories that replace a set of rows (delete, then save, then commit): the failure must reach
/// the caller, so that the commit never runs and the deleted rows come back.
/// </summary>
public sealed class SaveFailureTests : IDisposable
{
    private const string Client = "web";

    private readonly string _directory;
    private readonly string _databasePath;
    private readonly DbContextOptions<TesserafinDbContext> _dbOptions;
    private readonly Guid _userId;
    private readonly Guid _itemId = Guid.NewGuid();

    public SaveFailureTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), "tesserafin-save-failure-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
        _databasePath = Path.Combine(_directory, "tesserafin.db");
        var builder = new DbContextOptionsBuilder<TesserafinDbContext>();
        new SqliteDatabaseProvider(null!, NullLogger<SqliteDatabaseProvider>.Instance).Initialise(
            builder,
            new DatabaseConfigurationOptions
            {
                DatabaseType = "Tesserafin-SQLite",
                CustomProviderOptions = new CustomDatabaseOptions
                {
                    PluginName = "Tesserafin-SQLite",
                    PluginAssembly = string.Empty,
                    ConnectionString = string.Empty,
                    Options =
                    {
                        new CustomDatabaseOption { Key = "path", Value = _databasePath },

                        // A writer that finds the database locked gives up after one second instead of
                        // sixty, so that a lock left behind by a failed save shows as a failure here.
                        new CustomDatabaseOption { Key = "command-timeout", Value = "1" },
                    },
                },
            });
        _dbOptions = builder.Options;

        using var context = CreateDbContext();
        context.Database.Migrate();
        var user = new User("viewer", "auth", "reset");
        context.Users.Add(user);
        context.SaveChanges();
        _userId = user.Id;
        context.CustomItemDisplayPreferences.AddRange(
            new CustomItemDisplayPreferences(_userId, _itemId, Client, "kept", "before"),
            new CustomItemDisplayPreferences(_userId, _itemId, Client, "also-kept", "before"));
        context.SaveChanges();
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_directory, true);
    }

    [Fact]
    public void SaveChanges_InjectedFailureAfterDelete_ReachesTheCallerAndRollsBack()
    {
        var failing = new FailingSaveInterceptor();
        Exception? error;
        using (var context = CreateDbContext(failing))
        {
            error = Record.Exception(() => ReplaceSet(context, ("new", "after")));
        }

        Assert.Equal(1, failing.Failures);
        AssertPreviousSetKept();
        Assert.IsType<InvalidOperationException>(error);
        AssertLaterWriteSucceeds();
    }

    [Fact]
    public async Task SaveChangesAsync_InjectedFailureAfterDelete_ReachesTheCallerAndRollsBack()
    {
        var failing = new FailingSaveInterceptor();
        var context = CreateDbContext(failing);
        Exception? error;
        await using (context.ConfigureAwait(false))
        {
            error = await Record.ExceptionAsync(() => ReplaceSetAsync(context, ("new", "after")));
        }

        Assert.Equal(1, failing.Failures);
        AssertPreviousSetKept();
        Assert.IsType<InvalidOperationException>(error);
        AssertLaterWriteSucceeds();
    }

    [Fact]
    public void SaveChanges_ConstraintViolationAfterDelete_ReachesTheCallerAndRollsBack()
    {
        // Two rows for one key break the unique index on (UserId, ItemId, Client, Key): SQLite itself
        // refuses the insert, after the delete of the previous set has run on the same transaction.
        Exception? error;
        using (var context = CreateDbContext())
        {
            error = Record.Exception(() => ReplaceSet(context, ("same", "a"), ("same", "b")));
        }

        AssertPreviousSetKept();
        AssertUniqueViolation(error);
        AssertLaterWriteSucceeds();
    }

    [Fact]
    public async Task SaveChangesAsync_ConstraintViolationAfterDelete_ReachesTheCallerAndRollsBack()
    {
        var context = CreateDbContext();
        Exception? error;
        await using (context.ConfigureAwait(false))
        {
            error = await Record.ExceptionAsync(() => ReplaceSetAsync(context, ("same", "a"), ("same", "b")));
        }

        AssertPreviousSetKept();
        AssertUniqueViolation(error);
        AssertLaterWriteSucceeds();
    }

    [Fact]
    public void SaveChanges_FailureInADisposedTransaction_LeavesNoLockBehind()
    {
        // The shape of MediaStreamRepository.SaveMediaStreams and ChapterRepository.SaveChapters: the
        // transaction is only disposed when the save throws, never rolled back explicitly. Disposing it
        // raises no transaction event, and must still give the turn back.
        var failing = new FailingSaveInterceptor();
        Exception? error;
        using (var context = CreateDbContext(failing))
        {
            error = Record.Exception(() =>
            {
                using var transaction = context.Database.BeginTransaction();
                Scope(context).ExecuteDelete();
                context.CustomItemDisplayPreferences.Add(NewRow(("new", "after")));
                context.SaveChanges();
                transaction.Commit();
            });
        }

        AssertPreviousSetKept();
        Assert.IsType<InvalidOperationException>(error);
        AssertLaterWriteSucceeds();
    }

    [Fact]
    public async Task SaveChangesAsync_FailureInADisposedTransaction_LeavesNoLockBehind()
    {
        var failing = new FailingSaveInterceptor();
        var context = CreateDbContext(failing);
        Exception? error;
        await using (context.ConfigureAwait(false))
        {
            error = await Record.ExceptionAsync(async () =>
            {
                var transaction = await context.Database.BeginTransactionAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
                await using (transaction.ConfigureAwait(false))
                {
                    await Scope(context).ExecuteDeleteAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
                    context.CustomItemDisplayPreferences.Add(NewRow(("new", "after")));
                    await context.SaveChangesAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
                    await transaction.CommitAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
                }
            });
        }

        AssertPreviousSetKept();
        Assert.IsType<InvalidOperationException>(error);
        AssertLaterWriteSucceeds();
    }

    [Fact]
    public void WriteThatWaitsTooLong_Fails_AndTheNextOneSucceeds()
    {
        using (var holder = CreateDbContext())
        {
            using var transaction = holder.Database.BeginTransaction();
            using var context = CreateDbContext();
            context.CustomItemDisplayPreferences.Add(NewRow(("late", "never")));

            Assert.Throws<TimeoutException>(() => context.SaveChanges());
        }

        AssertPreviousSetKept();
        AssertLaterWriteSucceeds();
    }

    [Fact]
    public void SaveChanges_Success_ReplacesTheSet()
    {
        using (var context = CreateDbContext())
        {
            ReplaceSet(context, ("new", "after"));
        }

        Assert.Equal(new Dictionary<string, string?> { ["new"] = "after" }, ReadSet());
    }

    private Dictionary<string, string?> ReadSet()
    {
        using var context = CreateDbContext();
        return Scope(context)
            .AsNoTracking()
            .ToDictionary(row => row.Key, row => row.Value);
    }

    // Rolls back explicitly on failure, as DisplayPreferencesManager does; the repositories that only
    // dispose the transaction are covered by SaveChanges_FailureInADisposedTransaction_LeavesNoLockBehind.
    private void ReplaceSet(TesserafinDbContext context, params (string Key, string Value)[] rows)
    {
        using var transaction = context.Database.BeginTransaction();
        try
        {
            Scope(context).ExecuteDelete();
            context.CustomItemDisplayPreferences.AddRange(rows.Select(NewRow));
            context.SaveChanges();
            transaction.Commit();
        }
        catch
        {
            transaction.Rollback();
            throw;
        }
    }

    private async Task ReplaceSetAsync(TesserafinDbContext context, params (string Key, string Value)[] rows)
    {
        var transaction = await context.Database.BeginTransactionAsync().ConfigureAwait(false);
        await using (transaction.ConfigureAwait(false))
        {
            try
            {
                await Scope(context).ExecuteDeleteAsync().ConfigureAwait(false);
                context.CustomItemDisplayPreferences.AddRange(rows.Select(NewRow));
                await context.SaveChangesAsync().ConfigureAwait(false);
                await transaction.CommitAsync().ConfigureAwait(false);
            }
            catch
            {
                await transaction.RollbackAsync().ConfigureAwait(false);
                throw;
            }
        }
    }

    private IQueryable<CustomItemDisplayPreferences> Scope(TesserafinDbContext context)
    {
        return context.CustomItemDisplayPreferences
            .Where(row => row.UserId.Equals(_userId) && row.ItemId.Equals(_itemId) && row.Client == Client);
    }

    private CustomItemDisplayPreferences NewRow((string Key, string Value) row)
    {
        return new CustomItemDisplayPreferences(_userId, _itemId, Client, row.Key, row.Value);
    }

    private static void AssertUniqueViolation(Exception? error)
    {
        var update = Assert.IsType<DbUpdateException>(error);
        Assert.Contains("UNIQUE constraint failed", update.InnerException?.Message, StringComparison.Ordinal);
    }

    private void AssertPreviousSetKept()
    {
        Assert.Equal(
            new Dictionary<string, string?> { ["kept"] = "before", ["also-kept"] = "before" },
            ReadSet());
    }

    private void AssertLaterWriteSucceeds()
    {
        // With a one-second timeout, a turn in the write queue or a transaction left behind by the failed
        // save makes this write fail.
        Exception? error = null;
        var writer = new Thread(() =>
        {
            try
            {
                using var context = CreateDbContext();
                context.CustomItemDisplayPreferences.Add(new CustomItemDisplayPreferences(_userId, _itemId, Client, "later", "write"));
                context.SaveChanges();
            }
            catch (Exception e)
            {
                error = e;
            }
        })
        {
            IsBackground = true,
        };
        writer.Start();
        Assert.True(writer.Join(TimeSpan.FromSeconds(10)), "A write from another thread is still blocked after the failed save.");
        Assert.Null(error);
        Assert.Equal("write", ReadSet()["later"]);
    }

    private TesserafinDbContext CreateDbContext(params IInterceptor[] interceptors)
    {
        var options = interceptors.Length == 0
            ? _dbOptions
            : new DbContextOptionsBuilder<TesserafinDbContext>(_dbOptions).AddInterceptors(interceptors).Options;
        return new TesserafinDbContext(
            options,
            NullLogger<TesserafinDbContext>.Instance,
            new SqliteDatabaseProvider(null!, NullLogger<SqliteDatabaseProvider>.Instance));
    }

    /// <summary>
    /// Fails the first save of the context, after any statement the caller ran before it.
    /// </summary>
    private sealed class FailingSaveInterceptor : SaveChangesInterceptor
    {
        public int Failures { get; private set; }

        public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
        {
            Failures++;
            throw new InvalidOperationException("Injected save failure.");
        }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            Failures++;
            throw new InvalidOperationException("Injected save failure.");
        }
    }
}
