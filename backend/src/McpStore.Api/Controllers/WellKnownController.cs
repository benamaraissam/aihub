using System.Text.Json.Nodes;
using McpStore.Api.Authentication;
using McpStore.Api.OAuth;
using McpStore.Application.OAuth;
using McpStore.Application.Options;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Cors;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace McpStore.Api.Controllers;

/// <summary>
/// OAuth 2.0 Protected Resource Metadata (RFC 9728) for the store's MCP endpoints and the RFC 8414 authorization
/// server metadata. With <c>OAuthServer:Enabled</c> (default) the store is the authorization server MCP clients use;
/// otherwise the documents point at the sign-in providers directly.
/// </summary>
[ApiController]
[AllowAnonymous]
[Tags("well-known")]
[EnableCors(OAuthController.PublicCorsPolicy)]
public sealed class WellKnownController(
    IOptions<StoreOptions> store,
    IOptions<OAuthServerOptions> oauth,
    AuthProviderRegistry providers,
    IOidcMetadataProvider metadata) : ControllerBase
{
    /// <summary>Protected resource metadata of <c>/mcp</c> (default document).</summary>
    [HttpGet("/.well-known/oauth-protected-resource")]
    public IActionResult ProtectedResource() => Json(Document("mcp"));

    /// <summary>Path-based protected resource metadata, e.g. <c>/.well-known/oauth-protected-resource/gateway/{slug}/mcp</c>.</summary>
    [HttpGet("/.well-known/oauth-protected-resource/{**path}")]
    public IActionResult ProtectedResourceForPath(string path) => Json(Document(path.Trim('/')));

    /// <summary>The store's authorization server metadata (or, when disabled, a mirror of the primary provider's).</summary>
    [HttpGet("/.well-known/oauth-authorization-server")]
    [HttpGet("/.well-known/openid-configuration")]
    public async Task<IActionResult> AuthorizationServer(CancellationToken cancellationToken) =>
        Json(oauth.Value.Enabled
            ? AuthorizationServerMetadata.Build(store.Value, oauth.Value)
            : await metadata.GetAsync(providers.Primary, cancellationToken));

    /// <summary>RFC 8414 path-suffixed alias of the development issuer's metadata.</summary>
    [HttpGet("/.well-known/oauth-authorization-server/dev-idp")]
    [HttpGet("/.well-known/openid-configuration/dev-idp")]
    public async Task<IActionResult> DevAuthorizationServer(CancellationToken cancellationToken) =>
        providers.Dev is { } dev ? Json(await metadata.GetAsync(dev, cancellationToken)) : NotFound();

    private JsonObject Document(string path)
    {
        var s = store.Value;

        // The store's own authorization server, or (disabled) every enabled provider: clients pick the first.
        IReadOnlyList<string> authorizationServers = oauth.Value.Enabled ? [s.PublicBase] : providers.All.Select(p => p.Issuer).ToList();
        IReadOnlyList<string> scopes = oauth.Value.Enabled ? OAuthScopes.Supported : providers.Primary.Scopes.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return new JsonObject
        {
            ["resource"] = $"{s.PublicBase}/{path}",
            ["authorization_servers"] = new JsonArray(authorizationServers.Select(x => (JsonNode)x).ToArray()),
            ["scopes_supported"] = new JsonArray(scopes.Select(x => (JsonNode)x).ToArray()),
            ["bearer_methods_supported"] = new JsonArray("header"),
            ["resource_name"] = path switch { "mcp" => $"{s.AppName} MCP endpoint", "mcp/saved" => $"{s.AppName} MCP endpoint (saved skills)", _ => $"{s.AppName} – {path}" },
            ["resource_documentation"] = $"{s.PublicBase}/docs",
        };
    }

    private ContentResult Json(JsonObject document) => Content(document.ToJsonString(), "application/json");
}
