namespace McpStore.Api.Authentication;

/// <summary>Authentication scheme and policy names.</summary>
public static class AuthSchemes
{
    /// <summary>Policy scheme that forwards to a provider's JwtBearer scheme (<c>Jwt.&lt;provider&gt;</c>), <see cref="Pat"/> or <see cref="Opaque"/>.</summary>
    public const string Store = "Store";

    /// <summary>Authentication type of identities built from provider JWTs.</summary>
    public const string Jwt = "Jwt";

    public const string Pat = "Pat";

    /// <summary>Store session tokens issued after a provider sign-in (<c>POST /api/auth/{provider}/token</c>).</summary>
    public const string Session = "Session";

    public const string Opaque = "Opaque";

    /// <summary>MCP access tokens issued by the store's own authorization server (<c>/oauth/token</c>).</summary>
    public const string McpAccess = "McpAccess";

    public const string AdminPolicy = "Admin";
}
