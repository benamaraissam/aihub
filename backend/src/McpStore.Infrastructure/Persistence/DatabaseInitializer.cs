using McpStore.Application.Options;
using McpStore.Application.Seeding;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace McpStore.Infrastructure.Persistence;

/// <summary>Applies migrations and seeds demo data at startup.</summary>
public sealed partial class DatabaseInitializer(
    StoreDbContext db,
    IOptions<DatabaseOptions> options,
    IOptions<StoreOptions> storeOptions,
    IDemoDataSeeder seeder,
    ILogger<DatabaseInitializer> logger)
{
    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        if (options.Value.MigrateOnStartup)
        {
            await db.Database.MigrateAsync(cancellationToken);
            LogMigrated(logger, db.Database.ProviderName ?? "unknown");
        }

        if (storeOptions.Value.SeedDemoData)
        {
            await seeder.SeedAsync(cancellationToken);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Database schema up to date ({Provider})")]
    private static partial void LogMigrated(ILogger logger, string provider);
}
