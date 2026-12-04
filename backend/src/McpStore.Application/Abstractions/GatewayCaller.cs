namespace McpStore.Application.Abstractions;

/// <summary>
/// An access token the caller of a gateway request presented directly, issued by one of the store's sign-in providers
/// for the store's backend application (e.g. a client app with its own Entra ID registration and a permission on the
/// store's API). Already validated by the authentication pipeline (signature, issuer, audience, lifetime).
/// </summary>
/// <param name="UserId">Store user the token was resolved to.</param>
/// <param name="Provider">Name of the sign-in provider that issued it.</param>
/// <param name="AccessToken">The raw token; never stored or logged.</param>
/// <param name="ExpiresAt">When the token expires.</param>
public sealed record CallerProviderToken(Guid UserId, string Provider, string AccessToken, DateTimeOffset ExpiresAt);

/// <summary>
/// The provider token of the current gateway request, if any: On-Behalf-Of exchanges it directly instead of a stored
/// sign-in. Flows with the request (like <c>GatewayClientHeaders</c>); kept in memory only.
/// </summary>
public static class GatewayCaller
{
    private static readonly AsyncLocal<CallerProviderToken?> Value = new();

    public static CallerProviderToken? Current
    {
        get => Value.Value;
        set => Value.Value = value;
    }
}
