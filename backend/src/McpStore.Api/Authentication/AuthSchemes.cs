namespace McpStore.Api.Authentication;

/// <summary>Authentication scheme and policy names.</summary>
public static class AuthSchemes
{
    /// <summary>Policy scheme that forwards to <see cref="Jwt"/>, <see cref="Pat"/> or <see cref="Opaque"/>.</summary>
    public const string Store = "Store";

    public const string Jwt = "Jwt";

    public const string Pat = "Pat";

    public const string Opaque = "Opaque";

    public const string AdminPolicy = "Admin";
}
