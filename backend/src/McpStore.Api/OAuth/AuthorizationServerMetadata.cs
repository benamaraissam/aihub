using System.Text.Json.Nodes;
using McpStore.Application.OAuth;
using McpStore.Application.Options;

namespace McpStore.Api.OAuth;

/// <summary>RFC 8414 metadata of the store's authorization server (also served as the OIDC discovery alias).</summary>
internal static class AuthorizationServerMetadata
{
    public static JsonObject Build(StoreOptions store, OAuthServerOptions options)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(options);
        var issuer = store.PublicBase;
        var document = new JsonObject
        {
            ["issuer"] = issuer,
            ["authorization_endpoint"] = $"{issuer}/oauth/authorize",
            ["token_endpoint"] = $"{issuer}/oauth/token",
            ["revocation_endpoint"] = $"{issuer}/oauth/revoke",
            ["jwks_uri"] = $"{issuer}/oauth/jwks",
            ["scopes_supported"] = Array(OAuthScopes.Supported),
            ["response_types_supported"] = Array(["code"]),
            ["response_modes_supported"] = Array(["query"]),
            ["grant_types_supported"] = Array(["authorization_code", "refresh_token"]),
            ["code_challenge_methods_supported"] = Array([Pkce.Method]),
            ["token_endpoint_auth_methods_supported"] = Array(["none", "client_secret_basic", "client_secret_post"]),
            ["revocation_endpoint_auth_methods_supported"] = Array(["none", "client_secret_basic", "client_secret_post"]),
            ["authorization_response_iss_parameter_supported"] = true,
            ["client_id_metadata_document_supported"] = options.ClientIdMetadataDocuments,
            ["service_documentation"] = $"{issuer}/docs",
        };
        if (options.DynamicClientRegistration)
        {
            document["registration_endpoint"] = $"{issuer}/oauth/register";
        }

        return document;
    }

    private static JsonArray Array(IEnumerable<string> values) => new(values.Select(v => (JsonNode)v).ToArray());
}
