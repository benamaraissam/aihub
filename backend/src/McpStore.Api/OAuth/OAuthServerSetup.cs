using McpStore.Application.Abstractions;

namespace McpStore.Api.OAuth;

/// <summary>Registers the web side of the store's OAuth authorization server.</summary>
public static class OAuthServerSetup
{
    public static IServiceCollection AddStoreOAuthServer(this IServiceCollection services)
    {
        services.AddScoped<IUpstreamIdentity, UpstreamIdentity>();
        services.AddAntiforgery(o =>
        {
            // Protects the consent form: only a page the store rendered in this browser can submit it.
            o.Cookie.Name = "mcp-store.oauth.af";
            o.Cookie.Path = "/oauth";
            o.Cookie.SameSite = SameSiteMode.Strict;
            o.Cookie.HttpOnly = true;
            o.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
            o.FormFieldName = "__af";
            o.HeaderName = null;
        });
        return services;
    }
}
