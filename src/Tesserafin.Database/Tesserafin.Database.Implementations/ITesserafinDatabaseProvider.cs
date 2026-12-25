using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Tesserafin.Database.Implementations.DbConfiguration;

namespace Tesserafin.Database.Implementations;

/// <summary>
/// Defines the type and extension points for multi database support.
/// </summary>
public interface ITesserafinDatabaseProvider
{
    /// <summary>
    /// Gets or Sets the Database Factory when initialisaition is done.
    /// </summary>
    IDbContextFactory<TesserafinDbContext>? DbContextFactory { get; set; }

    /// <summary>
    /// Initialises reefins EFCore database access.
    /// </summary>
    /// <param name="options">The EFCore database options.</param>
    /// <param name="databaseConfiguration">The Tesserafin database options.</param>
    void Initialise(DbContextOptionsBuilder options, DatabaseConfigurationOptions databaseConfiguration);

    /// <summary>
    /// Will be invoked when EFCore wants to build its model.
    /// </summary>
    /// <param name="modelBuilder">The ModelBuilder from EFCore.</param>
    void OnModelCreating(ModelBuilder modelBuilder);

    /// <summary>
    /// Will be invoked when EFCore wants to configure its model.
    /// </summary>
    /// <param name="configurationBuilder">The ModelConfigurationBuilder from EFCore.</param>
    void ConfigureConventions(ModelConfigurationBuilder configurationBuilder);

    /// <summary>
    /// Tells the query planner what the tables of a library look like. Without it, some queries take minutes in a
    /// large library.
    /// </summary>
    /// <param name="context">A context of the database, whose schema is the one of this server.</param>
    void WriteStatistics(TesserafinDbContext context);

    /// <summary>
    /// If supported this should run any periodic maintaince tasks.
    /// </summary>
    /// <param name="cancellationToken">The token to abort the operation.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    Task RunScheduledOptimisation(CancellationToken cancellationToken);

    /// <summary>
    /// Closes the connections that wait to be used again, when the server stops.
    /// </summary>
    void CloseConnections();

    /// <summary>
    /// Copies the database to a file of its own, while the server uses it.
    /// </summary>
    /// <returns>The file. The caller deletes it.</returns>
    string SaveCopy();

    /// <summary>
    /// Replaces the database by a copy. If the copy is damaged, the database stays as it is.
    /// </summary>
    /// <param name="path">The copy.</param>
    /// <exception cref="InvalidDataException">The copy is damaged.</exception>
    void RestoreCopy(string path);
}
