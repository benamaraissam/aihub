using System.Text.Json.Nodes;
using McpStore.Api.DevIdp;
using McpStore.Application.Options;
using Microsoft.Extensions.Caching.Memory;

namespace McpStore.Api.Authentication;

/// <summary>Resolves the authorization server metadata (OIDC discovery) of a sign-in provider.</summary>
public interface IOidcMetadataProvider
{
    Task<JsonObject> GetAsync(AuthProvider provider, CancellationToken cancellationToken = default);
}

/// <summary>Dev provider: the in-process issuer; others: cached HTTP discovery.</summary>
public sealed class OidcMetadataProvider(
    IServiceProvider services,
    IHttpClientFactory httpClientFactory,
    IMemoryCache cache) : IOidcMetadataProvider
{
    public async Task<JsonObject> GetAsync(AuthProvider provider, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(provider);
        if (provider.IsDev)
        {
            return services.GetRequiredService<DevIdentityProvider>().DiscoveryDocument();
        }

        var url = provider.DiscoveryUrl;
        var document = await cache.GetOrCreateAsync($"oidc-discovery:{url}", async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(1);
            using var client = httpClientFactory.CreateClient("oidc");
            var json = await client.GetStringAsync(new Uri(url), cancellationToken);
            return JsonNode.Parse(json) as JsonObject ?? [];
        });
        return (JsonObject)document!.DeepClone();
    }
}
