using System.Text.Json.Nodes;
using McpStore.Api.DevIdp;
using McpStore.Application.Options;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace McpStore.Api.Authentication;

/// <summary>Resolves the authorization server metadata (OIDC discovery) of the configured provider.</summary>
public interface IOidcMetadataProvider
{
    Task<JsonObject> GetAsync(CancellationToken cancellationToken = default);
}

/// <summary>Dev mode: the in-process issuer; OIDC mode: cached HTTP discovery.</summary>
public sealed class OidcMetadataProvider(
    IOptions<AuthOptions> auth,
    IOptions<StoreOptions> store,
    IServiceProvider services,
    IHttpClientFactory httpClientFactory,
    IMemoryCache cache) : IOidcMetadataProvider
{
    public async Task<JsonObject> GetAsync(CancellationToken cancellationToken = default)
    {
        if (auth.Value.Mode == AuthMode.Dev)
        {
            return services.GetRequiredService<DevIdentityProvider>().DiscoveryDocument();
        }

        var url = auth.Value.MetadataAddress
            ?? $"{auth.Value.EffectiveIssuer(store.Value)}/.well-known/openid-configuration";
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
