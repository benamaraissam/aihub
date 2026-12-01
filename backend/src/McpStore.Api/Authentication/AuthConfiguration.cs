using McpStore.Application.Options;

namespace McpStore.Api.Authentication;

/// <summary>
/// Reads the authentication settings: the <c>Auth</c> section, then Agentic's <c>AuthProviders:&lt;name&gt;</c> section on
/// top of <c>Auth:Providers:&lt;name&gt;</c> (same provider name = same provider; values from <c>AuthProviders</c> win).
/// </summary>
public static class AuthConfiguration
{
    public static void Bind(IConfiguration configuration, AuthOptions options)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(options);
        configuration.GetSection(AuthOptions.SectionName).Bind(options);
        foreach (var section in configuration.GetSection(AuthOptions.ProvidersSectionName).GetChildren())
        {
            if (!options.Providers.TryGetValue(section.Key, out var provider))
            {
                provider = new AuthProviderOptions();
                options.Providers[section.Key] = provider;
            }

            section.Bind(provider);
        }
    }

    public static AuthOptions Read(IConfiguration configuration)
    {
        var options = new AuthOptions();
        Bind(configuration, options);
        return options;
    }

    /// <summary>A provider's raw setting, from <c>AuthProviders</c> or the legacy <c>Auth:Providers</c> section.</summary>
    public static string? ProviderSetting(IConfiguration configuration, string provider, string key)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return configuration[$"{AuthOptions.ProvidersSectionName}:{provider}:{key}"] is { Length: > 0 } value
            ? value
            : configuration[$"{AuthOptions.SectionName}:Providers:{provider}:{key}"];
    }
}
