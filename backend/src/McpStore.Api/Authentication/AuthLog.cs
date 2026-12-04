using McpStore.Application.Options;
using Microsoft.IdentityModel.JsonWebTokens;

namespace McpStore.Api.Authentication;

/// <summary>
/// Diagnostics of bearer authentication and of the On-Behalf-Of setup. Only token metadata is logged (issuer, audience,
/// client app, version, expiry), never a token, a secret or a user's personal claims.
/// </summary>
internal static partial class AuthLog
{
    public const string Category = "McpStore.Api.Authentication";

    /// <summary>Claims of a token that explain a rejection (read without validation, metadata only).</summary>
    public static (string Issuer, string Audience, string ClientApp, string Version, string Expires) Describe(string? token)
    {
        try
        {
            var jwt = new JsonWebToken(token);
            string Claim(string name) => jwt.TryGetPayloadValue<object>(name, out var v) ? v?.ToString() ?? "-" : "-";
            var audience = string.Join(' ', jwt.Audiences);
            var clientApp = Claim("azp") is "-" ? Claim("appid") : Claim("azp");
            return (jwt.Issuer ?? "-", audience.Length > 0 ? audience : "-", clientApp, Claim("ver"), jwt.ValidTo == DateTime.MinValue ? "-" : jwt.ValidTo.ToString("O", System.Globalization.CultureInfo.InvariantCulture));
        }
        catch (ArgumentException)
        {
            return ("not a JWT", "-", "-", "-", "-");
        }
    }

    /// <summary>
    /// Why the website sign-in of <paramref name="provider"/> cannot give On-Behalf-Of an assertion, or <c>null</c> when it
    /// can (separate browser and backend apps, a backend secret, the backend API in <c>Scopes</c>).
    /// </summary>
    public static string? WebsiteOnBehalfOfProblem(AuthProvider provider, bool hasSecret)
    {
        if (provider.IsDev)
        {
            return null;
        }

        if (provider.Type != AuthProviderType.AzureAd)
        {
            return $"provider type {provider.Type} (On-Behalf-Of needs Entra ID)";
        }

        if (!hasSecret)
        {
            return "no ClientSecret for the backend app (ClientId): no On-Behalf-Of at all (website, MCP clients, client apps)";
        }

        if (string.Equals(provider.SpaClientId, provider.ClientId, StringComparison.OrdinalIgnoreCase))
        {
            return "SpaClientId and ClientId are the same app: use a separate backend app with a secret";
        }

        string[] oidc = ["openid", "profile", "email", "offline_access"];
        if (!provider.Scopes.Split(' ', StringSplitOptions.RemoveEmptyEntries).Any(s => !oidc.Contains(s, StringComparer.Ordinal)))
        {
            return "Scopes has no scope of the backend app's API (e.g. api://<backend>/<scope>): the browser's token is not issued for the backend";
        }

        return null;
    }

    [LoggerMessage(Level = LogLevel.Information, Message =
        "Sign-in provider {Provider} ({Type}): issuer {Issuer}, ClientId (backend) {ClientId}, SpaClientId {SpaClientId}, accepted audiences {Audience}, Scopes '{Scopes}', ClientSecret {HasSecret}, accepted issuers {AcceptedIssuers}")]
    public static partial void ProviderConfigured(ILogger logger, string provider, AuthProviderType type, string issuer, string clientId, string spaClientId, string audience, string scopes, string hasSecret, string acceptedIssuers);

    [LoggerMessage(Level = LogLevel.Information, Message = "Sign-in provider {Provider}: On-Behalf-Of from the website sign-in is available")]
    public static partial void WebsiteOnBehalfOfReady(ILogger logger, string provider);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Sign-in provider {Provider}: On-Behalf-Of from the website sign-in is not available: {Problem}")]
    public static partial void WebsiteOnBehalfOfUnavailable(ILogger logger, string provider, string problem);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Sign-in provider {Provider}: Scopes asks for {Resource}, which is not an accepted audience. Entra ID v1 tokens (requestedAccessTokenVersion null or 1) carry it as 'aud' and would be refused: add it to AuthProviders:{ConfigKey}:AcceptedAudiences.")]
    public static partial void V1AudienceNotAccepted(ILogger logger, string provider, string resource, string configKey);

    [LoggerMessage(Level = LogLevel.Warning, Message =
        "Bearer token rejected by provider {Provider} on {Path}: {Failure} ({Detail}). Token iss={Issuer} aud={Audience} azp={ClientApp} ver={Version} exp={Expires}; expected issuers {ExpectedIssuers}, audience {ExpectedAudience}")]
    public static partial void TokenRejected(ILogger logger, string provider, string path, string failure, string detail, string issuer, string audience, string clientApp, string version, string expires, string expectedIssuers, string expectedAudience);

    [LoggerMessage(Level = LogLevel.Warning, Message = "No sign-in provider accepts the bearer token's issuer {Issuer} on {Path}: trying {Scheme}, which will reject it. Accepted issuers: {AcceptedIssuers}")]
    public static partial void UnknownIssuer(ILogger logger, string issuer, string path, string scheme, string acceptedIssuers);
}

/// <summary>Logs each sign-in provider's settings and On-Behalf-Of readiness at startup (no secret values).</summary>
internal sealed class ProviderConfigurationReport(AuthProviderRegistry registry, Microsoft.Extensions.Options.IOptions<AuthOptions> auth, ILoggerFactory loggers) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        var logger = loggers.CreateLogger(AuthLog.Category);
        foreach (var p in registry.All)
        {
            var hasSecret = auth.Value.ClientSecretFor(p.Name) is not null;
            AuthLog.ProviderConfigured(logger, p.Name, p.Type, p.Issuer, p.ClientId, p.SpaClientId, p.ValidAudiences.Count > 0 ? string.Join(", ", p.ValidAudiences) : "(not validated)", p.Scopes, hasSecret ? "set" : "not set", string.Join(", ", p.ValidIssuers.Where(i => !i.EndsWith('/')).Distinct(StringComparer.Ordinal)));
            if (p.Type != AuthProviderType.AzureAd)
            {
                continue; // On-Behalf-Of is an Entra ID grant
            }

            if (AuthLog.WebsiteOnBehalfOfProblem(p, hasSecret) is { } problem)
            {
                AuthLog.WebsiteOnBehalfOfUnavailable(logger, p.Name, problem);
            }
            else
            {
                AuthLog.WebsiteOnBehalfOfReady(logger, p.Name);
            }

            // v1 tokens carry the Application ID URI the client asked for: it must be accepted too.
            foreach (var resource in ApiResources(p.Scopes).Where(r => p.ValidAudiences.Count > 0 && !p.ValidAudiences.Contains(r, StringComparer.Ordinal)))
            {
                AuthLog.V1AudienceNotAccepted(logger, p.Name, resource, p.ConfiguredName);
            }
        }

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>Application ID URIs of the API scopes in <paramref name="scopes"/> (<c>api://x/scope</c> → <c>api://x</c>).</summary>
    internal static IEnumerable<string> ApiResources(string scopes) =>
        scopes.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(s => s.StartsWith("api://", StringComparison.OrdinalIgnoreCase) && s.LastIndexOf('/') > "api://".Length)
            .Select(s => s[..s.LastIndexOf('/')])
            .Distinct(StringComparer.Ordinal);
}
