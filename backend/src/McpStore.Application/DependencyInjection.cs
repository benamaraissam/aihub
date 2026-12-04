using System.Text.Json;
using FluentValidation;
using McpStore.Application.Interfaces;
using McpStore.Application.Services;
using Microsoft.Extensions.DependencyInjection;

namespace McpStore.Application;

/// <summary>Registers application services.</summary>
public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddSingleton(TimeProvider.System);
        ValidatorOptions.Global.LanguageManager.Culture = System.Globalization.CultureInfo.GetCultureInfo("en");
        ValidatorOptions.Global.PropertyNameResolver = (_, member, _) =>
            member is null ? null : JsonNamingPolicy.SnakeCaseLower.ConvertName(member.Name);
        ValidatorOptions.Global.DisplayNameResolver = (_, member, _) =>
            member is null ? null : JsonNamingPolicy.SnakeCaseLower.ConvertName(member.Name);
        services.AddValidatorsFromAssembly(typeof(DependencyInjection).Assembly, includeInternalTypes: true);
        services.AddScoped<IUserProvisioningService, UserProvisioningService>();
        services.AddScoped<IAccessTokenService, AccessTokenService>();
        services.AddScoped<ICatalogService, CatalogService>();
        services.AddScoped<IServerService, ServerService>();
        services.AddScoped<ISkillService, SkillService>();
        services.AddScoped<IAdminService, AdminService>();
        services.AddScoped<IShareService, ShareService>();
        services.AddScoped<ITeamService, TeamService>();
        services.AddScoped<IConnectionService, ConnectionService>();
        services.AddScoped<IUserConnectionFlow, UserConnectionFlow>();
        services.AddScoped<IProviderSignIns, ProviderSignIns>();
        services.AddScoped<IServerToolsService, ServerToolsService>();
        services.AddScoped<RemoteServerProbe>();
        services.AddScoped<ICatalogIconService, CatalogIconService>();
        services.AddScoped<DevOpsService>();
        services.AddScoped<IDevOpsService>(sp => sp.GetRequiredService<DevOpsService>());
        services.AddScoped<IDevOpsSync>(sp => sp.GetRequiredService<DevOpsService>());
        services.AddScoped<Abstractions.IConnectionCredentials, ConnectionCredentials>();
        services.AddScoped<Marketplace.IMarketplaceService, Marketplace.MarketplaceService>();
        services.AddScoped<Registry.IRegistryV0Service, Registry.RegistryV0Service>();
        services.AddScoped<OAuth.IOAuthClientRegistry, OAuth.OAuthClientRegistry>();
        services.AddScoped<OAuth.IOAuthAuthorizationService, OAuth.OAuthAuthorizationService>();
        services.AddScoped<OAuth.IOAuthTokenService, OAuth.OAuthTokenService>();
        services.AddScoped<OAuth.IOAuthClientAdminService, OAuth.OAuthClientAdminService>();
        return services;
    }
}
