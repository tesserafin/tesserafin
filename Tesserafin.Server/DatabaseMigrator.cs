using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging;
using Tesserafin.Database.Implementations;
using Tesserafin.Server.ServerSetupApp;

namespace Tesserafin.Server;

/// <summary>
/// Brings the database to the schema of this server, before anything uses it.
/// </summary>
/// <param name="contexts">Opens the database.</param>
/// <param name="database">Saves the database before it changes, and puts it back if a migration fails.</param>
/// <param name="startupLogger">Shows the progress on the startup page.</param>
/// <param name="logger">The logger.</param>
internal sealed class DatabaseMigrator(
    IDbContextFactory<TesserafinDbContext> contexts,
    ITesserafinDatabaseProvider database,
    IStartupLogger<DatabaseMigrator> startupLogger,
    ILogger<DatabaseMigrator> logger)
{
    /// <summary>
    /// Creates the database, or applies the migrations it does not have yet.
    /// </summary>
    /// <returns>A task that ends when the database is ready.</returns>
    /// <exception cref="InvalidOperationException">This server cannot use the database: its version is too old, or newer than the server.</exception>
    public async Task MigrateAsync()
    {
        database.DbContextFactory = contexts;
        var log = startupLogger.With(logger).BeginGroup($"Database");
        var context = await contexts.CreateDbContextAsync().ConfigureAwait(false);
        await using (context.ConfigureAwait(false))
        {
            var known = context.Database.GetMigrations().ToArray();
            var applied = (await context.Database.GetAppliedMigrationsAsync().ConfigureAwait(false)).ToArray();
            CheckSupported(known, applied);

            var pending = known.Except(applied).ToArray();
            log.LogInformation("{Pending} database migrations to apply", pending.Length);
            if (pending.Length > 0)
            {
                await ApplyAsync(context, pending, applied.Length == 0, log).ConfigureAwait(false);
            }

            database.WriteStatistics(context);
        }
    }

    private async Task ApplyAsync(TesserafinDbContext context, string[] pending, bool isNew, IStartupLogger<DatabaseMigrator> log)
    {
        // A server killed during a migration leaves its lock behind, and Entity Framework would wait for
        // it forever. Nobody else migrates this database: a data directory belongs to one server.
        if (await context.Database.CanConnectAsync().ConfigureAwait(false))
        {
            await context.Database.ExecuteSqlRawAsync("DROP TABLE IF EXISTS \"__EFMigrationsLock\"").ConfigureAwait(false);
        }

        var copy = isNew ? null : database.SaveCopy();
        var migrator = context.GetService<IMigrator>();
        for (var i = 0; i < pending.Length; i++)
        {
            SetupServer.ReportActivity(StartupActivity.Migration(i + 1, pending.Length));
            try
            {
                await migrator.MigrateAsync(pending[i]).ConfigureAwait(false);
                log.LogInformation("Migration {Name} was successfully applied", pending[i]);
            }
            catch (Exception ex)
            {
                log.LogCritical(ex, "Migration {Name} failed", pending[i]);
                if (copy is not null)
                {
                    database.RestoreCopy(copy);
                    File.Delete(copy);
                    log.LogInformation("The database is back to its state before the migrations");
                }

                throw;
            }
        }

        if (copy is not null)
        {
            // Kept until the next migrations: with it, the version before this one can start again. Any file with
            // another name than SaveCopy gives is not the server's, and stays.
            var olderCopies = Directory.EnumerateFiles(Path.GetDirectoryName(copy)!)
                .Where(path => path != copy && Regex.IsMatch(Path.GetFileName(path), "^[0-9]{17}_tesserafin\\.db$"))
                .ToArray();
            foreach (var older in olderCopies)
            {
                try
                {
                    File.Delete(older);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    log.LogWarning(ex, "The older copy {Path} could not be deleted", older);
                }
            }

            log.LogInformation("The database as it was before the migrations is kept in {Path}", copy);
        }
    }

    /// <summary>
    /// Refuses a database that this server would damage.
    /// </summary>
    /// <param name="known">The migrations of this server, oldest first.</param>
    /// <param name="applied">The migrations of the database.</param>
    private static void CheckSupported(string[] known, string[] applied)
    {
        if (applied.Length == 0)
        {
            return;
        }

        if (!applied.Contains(known[0], StringComparer.Ordinal))
        {
            throw new InvalidOperationException("This database comes from a version older than 0.3.0. Start Tesserafin 0.3.0 once with it, then this version.");
        }

        // Ids start with a date. Older unknown ones are the steps that led to the first migration of this server.
        var newer = applied.Where(id => string.CompareOrdinal(id, known[0]) > 0).Except(known).FirstOrDefault();
        if (newer is not null)
        {
            throw new InvalidOperationException($"This database comes from a newer version of Tesserafin (it has the migration {newer}). Start that version, or restore a backup made with this one.");
        }
    }
}
