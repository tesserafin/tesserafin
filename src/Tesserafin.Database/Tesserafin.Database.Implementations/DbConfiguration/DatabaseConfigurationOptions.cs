namespace Tesserafin.Database.Implementations.DbConfiguration;

/// <summary>
/// The options of the server's database.
/// </summary>
public class DatabaseConfigurationOptions
{
    /// <summary>
    /// Gets or sets the type of the database.
    /// </summary>
    public required string DatabaseType { get; set; }

    /// <summary>
    /// Gets or sets the options required to use a custom database provider.
    /// </summary>
    public CustomDatabaseOptions? CustomProviderOptions { get; set; }

    /// <summary>
    /// Gets or sets how writes to the database are locked: "NoLock", "Pessimistic" or "Optimistic".
    /// Defaults to "NoLock".
    /// </summary>
    public DatabaseLockingBehaviorTypes LockingBehavior { get; set; }
}
