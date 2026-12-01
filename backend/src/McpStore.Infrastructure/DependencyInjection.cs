using McpStore.Application.Abstractions;
using McpStore.Application.Options;
using McpStore.Infrastructure.Persistence;
using McpStore.Infrastructure.Security;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace McpStore.Infrastructure;

/// <summary>Registers persistence, security and runtime adapters.</summary>
public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        services.Configure<DatabaseOptions>(configuration.GetSection(DatabaseOptions.SectionName));
        var database = configuration.GetSection(DatabaseOptions.SectionName).Get<DatabaseOptions>() ?? new DatabaseOptions();
        var store = configuration.GetSection(StoreOptions.SectionName).Get<StoreOptions>() ?? new StoreOptions();
        var connectionString = configuration.GetConnectionString("Store");

        if (database.Provider == DatabaseProvider.Postgres)
        {
            if (string.IsNullOrWhiteSpace(connectionString))
            {
                throw new InvalidOperationException(
                    "ConnectionStrings:Store is required for PostgreSQL (the default database), e.g. "
                    + "Host=127.0.0.1;Port=5432;Database=mcpstore;Username=mcpstore;Password=<password>. "
                    + "Locally: docker compose up -d db. To use SQLite instead, set Database:Provider=Sqlite.");
            }

            services.AddDbContext<PostgresStoreDbContext>(o => o.UseNpgsql(connectionString, n => n.UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery)));
            services.AddScoped<StoreDbContext>(sp => sp.GetRequiredService<PostgresStoreDbContext>());
        }
        else
        {
            if (string.IsNullOrWhiteSpace(connectionString))
            {
                Directory.CreateDirectory(store.DataDirectory);
                connectionString = $"Data Source={Path.Combine(store.DataDirectory, "mcp-store.db")}";
            }

            services.AddDbContext<SqliteStoreDbContext>(o => o.UseSqlite(connectionString, n => n.UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery)));
            services.AddScoped<StoreDbContext>(sp => sp.GetRequiredService<SqliteStoreDbContext>());
        }

        services.AddScoped<IStoreDbContext>(sp => sp.GetRequiredService<StoreDbContext>());
        services.AddScoped<DatabaseInitializer>();
        services.AddScoped<IDatabaseSeeder, DefaultCategoriesSeeder>();

        services.AddDataProtection()
            .SetApplicationName("McpStore")
            .PersistKeysToDbContext<StoreDbContext>();
        services.AddSingleton<ISecretProtector, DataProtectionSecretProtector>();
        services.AddOptions<Gateway.GatewayOptions>().Bind(configuration.GetSection(Gateway.GatewayOptions.SectionName));
        services.AddHttpClient(Remote.RemoteConnector.HttpClientName, c => c.Timeout = TimeSpan.FromSeconds(30));
        services.AddScoped<IRemoteConnector, Remote.RemoteConnector>();
        services.AddHttpClient(DevOps.AzureDevOpsClient.HttpClientName, c => c.Timeout = TimeSpan.FromSeconds(30));
        services.AddScoped<IAzureDevOpsClient, DevOps.AzureDevOpsClient>();
        services.AddHttpClient(OAuth.ClientMetadataDocumentFetcher.HttpClientName)
            .ConfigurePrimaryHttpMessageHandler(sp => OAuth.ClientMetadataDocumentFetcher.CreateHandler(
                sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<OAuthServerOptions>>().Value));
        services.AddScoped<IClientMetadataDocumentFetcher, OAuth.ClientMetadataDocumentFetcher>();
        services.AddHostedService<DevOps.DevOpsSyncWorker>();
        services.AddSingleton<Gateway.GatewayManager>();
        services.AddSingleton<IGatewayRuntime>(sp => sp.GetRequiredService<Gateway.GatewayManager>());
        services.AddHostedService(sp => sp.GetRequiredService<Gateway.GatewayManager>());
        services.AddSingleton<IGitMarketplace, Marketplace.GitMarketplace>();
        return services;
    }
}
