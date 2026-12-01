using McpStore.Application.Abstractions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace McpStore.Infrastructure.Persistence;

/// <summary>Applies migrations at startup, then runs the registered seeders (none in the store: it starts empty).</summary>
public sealed partial class DatabaseInitializer(
    StoreDbContext db,
    IOptions<DatabaseOptions> options,
    IEnumerable<IDatabaseSeeder> seeders,
    ILogger<DatabaseInitializer> logger)
{
    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        if (options.Value.MigrateOnStartup)
        {
            await db.Database.MigrateAsync(cancellationToken);
            LogMigrated(logger, db.Database.ProviderName ?? "unknown");
        }

        foreach (var seeder in seeders)
        {
            await seeder.SeedAsync(cancellationToken);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Database schema up to date ({Provider})")]
    private static partial void LogMigrated(ILogger logger, string provider);
}
