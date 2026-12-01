using McpStore.Application.Interfaces;
using McpStore.Application.Options;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace McpStore.Infrastructure.DevOps;

/// <summary>Publishes a new version of auto-updated skills when their Azure DevOps folder changes.</summary>
public sealed partial class DevOpsSyncWorker(IServiceScopeFactory scopes, IOptions<AzureDevOpsOptions> options, TimeProvider clock, ILogger<DevOpsSyncWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled || options.Value.SyncInterval <= TimeSpan.Zero)
        {
            return;
        }

        using var timer = new PeriodicTimer(options.Value.SyncInterval, clock);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                await using var scope = scopes.CreateAsyncScope();
                try
                {
                    var updated = await scope.ServiceProvider.GetRequiredService<IDevOpsSync>().SyncAutoUpdatedAsync(null, stoppingToken);
                    if (updated > 0)
                    {
                        LogUpdated(logger, updated);
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    LogFailed(logger, ex);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // shutting down
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Azure DevOps sync published {Count} new skill version(s)")]
    private static partial void LogUpdated(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Azure DevOps sync failed")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}
