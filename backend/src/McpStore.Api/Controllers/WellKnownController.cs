using System.Text.Json.Nodes;
using McpStore.Api.Authentication;
using McpStore.Application.Options;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace McpStore.Api.Controllers;

/// <summary>
/// OAuth 2.0 Protected Resource Metadata (RFC 9728) for the store's MCP endpoints, plus RFC 8414 / OIDC aliases of the
/// authorization server metadata so MCP clients that only probe the resource host can discover it.
/// </summary>
[ApiController]
[AllowAnonymous]
[Tags("well-known")]
public sealed class WellKnownController(IOptions<StoreOptions> store, AuthProviderRegistry providers, IOidcMetadataProvider metadata) : ControllerBase
{
    /// <summary>Protected resource metadata of <c>/mcp</c> (default document).</summary>
    [HttpGet("/.well-known/oauth-protected-resource")]
    public IActionResult ProtectedResource() => Json(Document("mcp"));

    /// <summary>Path-based protected resource metadata, e.g. <c>/.well-known/oauth-protected-resource/gateway/{slug}/mcp</c>.</summary>
    [HttpGet("/.well-known/oauth-protected-resource/{**path}")]
    public IActionResult ProtectedResourceForPath(string path) => Json(Document(path.Trim('/')));

    /// <summary>Mirror of the primary provider's authorization server metadata.</summary>
    [HttpGet("/.well-known/oauth-authorization-server")]
    [HttpGet("/.well-known/openid-configuration")]
    public async Task<IActionResult> AuthorizationServer(CancellationToken cancellationToken) =>
        Json(await metadata.GetAsync(providers.Primary, cancellationToken));

    /// <summary>RFC 8414 path-suffixed alias of the development issuer's metadata.</summary>
    [HttpGet("/.well-known/oauth-authorization-server/dev-idp")]
    [HttpGet("/.well-known/openid-configuration/dev-idp")]
    public async Task<IActionResult> DevAuthorizationServer(CancellationToken cancellationToken) =>
        providers.Dev is { } dev ? Json(await metadata.GetAsync(dev, cancellationToken)) : NotFound();

    private JsonObject Document(string path)
    {
        var s = store.Value;
        var scopes = new JsonArray(providers.Primary.Scopes.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(x => (JsonNode)x).ToArray());
        return new JsonObject
        {
            ["resource"] = $"{s.PublicBase}/{path}",
            // Every enabled provider is trusted; MCP clients usually pick the first (the primary).
            ["authorization_servers"] = new JsonArray(providers.All.Select(p => (JsonNode)p.Issuer).ToArray()),
            ["scopes_supported"] = scopes,
            ["bearer_methods_supported"] = new JsonArray("header"),
            ["resource_name"] = path == "mcp" ? $"{s.AppName} MCP endpoint" : $"{s.AppName} – {path}",
            ["resource_documentation"] = $"{s.PublicBase}/docs",
        };
    }

    private ContentResult Json(JsonObject document) => Content(document.ToJsonString(), "application/json");
}
