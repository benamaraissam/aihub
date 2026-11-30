namespace McpStore.Api.Authentication;

/// <summary>Authentication scheme and policy names.</summary>
public static class AuthSchemes
{
    /// <summary>Policy scheme that forwards to a provider's JwtBearer scheme (<c>Jwt.&lt;provider&gt;</c>), <see cref="Pat"/> or <see cref="Opaque"/>.</summary>
    public const string Store = "Store";

    /// <summary>Authentication type of identities built from provider JWTs.</summary>
    public const string Jwt = "Jwt";

    public const string Pat = "Pat";

    public const string Opaque = "Opaque";

    public const string AdminPolicy = "Admin";
}
