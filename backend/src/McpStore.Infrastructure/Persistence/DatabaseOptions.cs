namespace McpStore.Infrastructure.Persistence;

/// <summary>Database provider.</summary>
public enum DatabaseProvider
{
    Sqlite,
    Postgres,
}

/// <summary><c>Database</c> configuration section (connection string: <c>ConnectionStrings:Store</c>).</summary>
public sealed class DatabaseOptions
{
    public const string SectionName = "Database";

    /// <summary>PostgreSQL by default (<c>ConnectionStrings:Store</c> required); SQLite for tests and quick local tries.</summary>
    public DatabaseProvider Provider { get; set; } = DatabaseProvider.Postgres;

    /// <summary>Apply pending migrations at startup (development / single instance).</summary>
    public bool MigrateOnStartup { get; set; } = true;
}
