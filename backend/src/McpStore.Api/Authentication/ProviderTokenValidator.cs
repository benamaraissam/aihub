using System.Collections.Concurrent;
using System.Security.Claims;
using McpStore.Api.DevIdp;
using McpStore.Application.Options;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace McpStore.Api.Authentication;

/// <summary>
/// Validates a token a provider gave the SPA (normally its ID token, as Agentic does): signature from the provider's
/// JWKS (cached, refreshed on unknown keys), issuer, audience (the SPA client id or the API audience) and lifetime.
/// </summary>
public sealed class ProviderTokenValidator(IServiceProvider services, IHttpClientFactory httpClientFactory, IOptions<AuthOptions> auth)
{
    private readonly ConcurrentDictionary<string, ConfigurationManager<OpenIdConnectConfiguration>> _configurations = new(StringComparer.Ordinal);

    public async Task<ClaimsIdentity> ValidateAsync(AuthProvider provider, string token, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(provider);
        var audiences = new[] { provider.SpaClientId, provider.ClientId }.Concat(provider.ValidAudiences).Where(a => !string.IsNullOrWhiteSpace(a)).Distinct(StringComparer.Ordinal).ToList();
        var parameters = new TokenValidationParameters
        {
            ValidIssuers = provider.ValidIssuers,
            ValidateIssuer = true,
            ValidAudiences = audiences,
            ValidateAudience = true,
            ValidateLifetime = true,
            RequireExpirationTime = true,
            ClockSkew = TimeSpan.FromSeconds(auth.Value.ClockSkewSeconds),
        };

        var handler = new JsonWebTokenHandler();
        if (provider.IsDev)
        {
            parameters.IssuerSigningKey = services.GetRequiredService<DevIdentityProvider>().SigningKey;
            return Result(await handler.ValidateTokenAsync(token, parameters));
        }

        var manager = _configurations.GetOrAdd(provider.Name, _ => new ConfigurationManager<OpenIdConnectConfiguration>(
            DiscoveryUrl(provider),
            new OpenIdConnectConfigurationRetriever(),
            new HttpDocumentRetriever(httpClientFactory.CreateClient("oidc")) { RequireHttps = provider.RequireHttpsMetadata }));
        parameters.IssuerSigningKeys = (await manager.GetConfigurationAsync(cancellationToken)).SigningKeys;
        var result = await handler.ValidateTokenAsync(token, parameters);
        if (result.Exception is SecurityTokenSignatureKeyNotFoundException)
        {
            // Key rotation: refresh the JWKS once and retry.
            manager.RequestRefresh();
            parameters.IssuerSigningKeys = (await manager.GetConfigurationAsync(cancellationToken)).SigningKeys;
            result = await handler.ValidateTokenAsync(token, parameters);
        }

        return Result(result);
    }

    /// <summary>
    /// Entra signs tokens of apps with an app-specific signing key (claims mapping, custom keys) with a key that is only
    /// published under <c>?appid={client id}</c>; that document also contains the tenant keys, so it is always used.
    /// </summary>
    private static string DiscoveryUrl(AuthProvider provider) =>
        provider.Type == AuthProviderType.AzureAd && provider.MetadataAddress is null
            ? $"{provider.DiscoveryUrl}?appid={Uri.EscapeDataString(provider.SpaClientId)}"
            : provider.DiscoveryUrl;

    private static ClaimsIdentity Result(TokenValidationResult result) =>
        result.IsValid ? result.ClaimsIdentity : throw result.Exception ?? new SecurityTokenValidationException("Invalid token");
}
