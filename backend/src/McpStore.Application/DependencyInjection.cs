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
        services.AddValidatorsFromAssembly(typeof(DependencyInjection).Assembly, includeInternalTypes: true);
        services.AddScoped<IUserProvisioningService, UserProvisioningService>();
        services.AddScoped<IAccessTokenService, AccessTokenService>();
        return services;
    }
}
