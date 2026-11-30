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

    public DatabaseProvider Provider { get; set; } = DatabaseProvider.Sqlite;

    /// <summary>Apply pending migrations at startup (development / single instance).</summary>
    public bool MigrateOnStartup { get; set; } = true;
}
