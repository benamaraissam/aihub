using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace McpStore.Infrastructure.Persistence;

/// <summary>Applies migrations and seeds demo data at startup.</summary>
public sealed partial class DatabaseInitializer(
    StoreDbContext db,
    IOptions<DatabaseOptions> options,
    ILogger<DatabaseInitializer> logger)
{
    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        if (options.Value.MigrateOnStartup)
        {
            await db.Database.MigrateAsync(cancellationToken);
            LogMigrated(logger, db.Database.ProviderName ?? "unknown");
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Database schema up to date ({Provider})")]
    private static partial void LogMigrated(ILogger logger, string provider);
}
