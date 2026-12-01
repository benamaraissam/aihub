using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using McpStore.Application.Abstractions;
using McpStore.Application.Access;
using McpStore.Application.DTOs;
using McpStore.Application.Exceptions;
using McpStore.Application.Interfaces;
using McpStore.Application.Options;
using McpStore.Domain.Entities;
using McpStore.Domain.Enums;
using McpStore.Domain.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace McpStore.Application.Services;

internal sealed class ConnectionService(
    IStoreDbContext db,
    ICurrentUser currentUser,
    ISecretProtector secrets,
    IRemoteConnector connector,
    IGatewayRuntime gateway,
    RemoteServerProbe probe,
    IOptions<StoreOptions> storeOptions,
    IUpstreamIdentity upstream,
    TimeProvider clock) : IConnectionService
{
    private const string ApiKeySecret = "api_key";
    private const string ClientSecret = "client_secret";

    public async Task<ConnectionDto> GetAsync(string slug, CancellationToken cancellationToken = default)
    {
        var (server, access) = await FindAsync(slug, AccessLevel.Viewer, cancellationToken);
        return await DtoAsync(server, access, cancellationToken);
    }

    public async Task<ConnectionDto> UpdateAsync(string slug, ConnectionUpdateRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var (server, access) = await FindAsync(slug, AccessLevel.Manager, cancellationToken);
        var remote = server.LatestVersion is { IsRemote: true } version && !string.IsNullOrEmpty(version.RemoteUrl);
        var errors = new Dictionary<string, string[]>();
        if (!Enum.IsDefined(request.Mode))
        {
            errors["mode"] = ["Unknown mode"];
        }

        if (request.Mode != ConnectionMode.None && !remote)
        {
            errors["mode"] = ["Connections apply to remote (Streamable HTTP / SSE) servers only"];
        }

        var stored = new Dictionary<string, string>(secrets.Unprotect(server.ConnectionSecretsProtected), StringComparer.Ordinal);
        Merge(stored, ApiKeySecret, request.ApiKey);
        Merge(stored, ClientSecret, request.ClientSecret);

        var previous = server.Connection ?? new RemoteConnectionSettings();
        var settings = new RemoteConnectionSettings
        {
            Mode = request.Mode,
            HeaderName = string.IsNullOrWhiteSpace(request.HeaderName) ? "Authorization" : request.HeaderName.Trim(),
            HeaderPrefix = request.HeaderPrefix ?? (string.IsNullOrWhiteSpace(request.HeaderName) || request.HeaderName.Trim().Equals("Authorization", StringComparison.OrdinalIgnoreCase) ? "Bearer " : string.Empty),
            PerUser = request.Mode == ConnectionMode.ApiKey && request.PerUser,
            AuthorizationEndpoint = Clean(request.AuthorizationEndpoint),
            TokenEndpoint = Clean(request.TokenEndpoint),
            RegistrationEndpoint = Clean(request.RegistrationEndpoint),
            ClientId = Clean(request.ClientId),
            Scopes = Clean(request.Scopes),
            Resource = Clean(request.Resource),
        };
        if (settings.Mode == ConnectionMode.OAuthOnBehalfOf)
        {
            // The middle tier is the store's own sign-in app (AuthProviders:*): only the downstream scope is needed.
            settings = settings with { AuthorizationEndpoint = null, TokenEndpoint = null, RegistrationEndpoint = null, ClientId = null, Resource = null };
        }

        switch (settings.Mode)
        {
            case ConnectionMode.ApiKey:
                if (!IsToken(settings.HeaderName))
                {
                    errors["header_name"] = ["Not a valid HTTP header name"];
                }

                if (!settings.PerUser && !stored.ContainsKey(ApiKeySecret))
                {
                    errors["api_key"] = ["Enter the shared API key (or let each user enter their own)"];
                }

                break;
            case ConnectionMode.OAuthClientCredentials when settings.ClientId is null:
                // The store's own application (AuthProviders:*) is the service account.
                if (upstream.AppClientId is null)
                {
                    errors["client_id"] = ["No sign-in provider has a ClientSecret: enter the client id and secret of a service account"];
                }

                if (settings.Scopes is null)
                {
                    errors["scopes"] = ["Enter the scope of the server's API, e.g. api://<application-id>/.default"];
                }

                break;
            case ConnectionMode.OAuthClientCredentials:
                RequireUrl(errors, "token_endpoint", settings.TokenEndpoint);
                if (!stored.ContainsKey(ClientSecret))
                {
                    errors["client_secret"] = ["Required with your own client id"];
                }

                break;
            case ConnectionMode.OAuthOnBehalfOf:
                if (settings.Scopes is null)
                {
                    errors["scopes"] = ["Enter the scope of the server's API, e.g. api://<application-id>/.default"];
                }

                break;
        }

        if (request.ProxyEnabled == true && !remote)
        {
            errors["proxy_enabled"] = ["Only remote servers can be proxied by owners; hosted stdio servers are enabled by admins"];
        }

        if (errors.Count > 0)
        {
            throw new ValidationException(errors.Values.First()[0], errors);
        }

        // Keep only the secrets the mode uses.
        if (settings.Mode != ConnectionMode.ApiKey || settings.PerUser)
        {
            stored.Remove(ApiKeySecret);
        }

        if (settings.Mode != ConnectionMode.OAuthClientCredentials || settings.ClientId is null)
        {
            stored.Remove(ClientSecret);
        }

        // Users' credentials belong to one mode / client: drop them when that changes.
        if (previous.Mode != settings.Mode || previous.PerUser != settings.PerUser)
        {
            var obsolete = await db.ServerCredentials.Where(c => c.ServerId == server.Id).ToListAsync(cancellationToken);
            db.ServerCredentials.RemoveRange(obsolete);
        }

        server.Connection = settings.Mode == ConnectionMode.None ? null : settings;
        server.ConnectionSecretsProtected = stored.Count == 0 ? null : secrets.Protect(stored);
        if (remote)
        {
            DeclareAuth(server, settings);
        }

        if (request.ProxyEnabled is { } proxy && remote)
        {
            server.GatewayEnabled = proxy;
        }

        server.UpdatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);
        ClientCredentialsCache.Forget(server.Id);
        OnBehalfOfCache.Forget(server.Id);
        await gateway.EvictAsync(server.Slug);
        return await DtoAsync(server, access, cancellationToken);
    }

    public async Task<ConnectionDiscoveryDto> DiscoverAsync(string slug, CancellationToken cancellationToken = default)
    {
        var (server, _) = await FindAsync(slug, AccessLevel.Manager, cancellationToken);
        var found = await connector.DiscoverAsync(RemoteUrl(server), cancellationToken);
        var entra = found.AuthorizationServers.Append(found.AuthorizationEndpoint).Append(found.TokenEndpoint).Any(ConnectionResource.IsEntra);
        var mode = entra ? ConnectionMode.OAuthOnBehalfOf
            : found.TokenEndpoint is not null ? ConnectionMode.OAuthClientCredentials
            : found.RequiresAuth ? ConnectionMode.ApiKey
            : ConnectionMode.None;
        return new ConnectionDiscoveryDto
        {
            RequiresAuth = found.RequiresAuth,
            Resource = found.Resource,
            AuthorizationServers = found.AuthorizationServers,
            AuthorizationEndpoint = found.AuthorizationEndpoint,
            TokenEndpoint = found.TokenEndpoint,
            RegistrationEndpoint = found.RegistrationEndpoint,
            ScopesSupported = found.ScopesSupported,
            SuggestedMode = mode,
            Message = mode switch
            {
                ConnectionMode.OAuthOnBehalfOf => found.ScopesSupported.Count > 0
                    ? "Protected by Microsoft Entra ID: On-Behalf-Of forwards each user's identity."
                    : "Protected by Microsoft Entra ID: choose On-Behalf-Of and enter the scope of its API (api://<application-id>/.default).",
                ConnectionMode.OAuthClientCredentials => "OAuth authorization server found: use a service account, or On-Behalf-Of if it is your Entra ID tenant.",
                ConnectionMode.ApiKey => "The server requires authentication but does not say how. If it is protected by Microsoft Entra ID, choose On-Behalf-Of and enter the scope of its API (api://<application-id>/.default); otherwise use an API key or a service account.",
                _ => "The server answered without authentication: it is probably open.",
            },
        };
    }

    public async Task<ConnectionTestDto> TestAsync(string slug, CancellationToken cancellationToken = default)
    {
        var (server, _) = await FindAsync(slug, AccessLevel.Viewer, cancellationToken);
        var result = await probe.ProbeAsync(server, currentUser.UserId, cancellationToken);
        return new ConnectionTestDto(result.Ok, result.ServerName, result.Tools.Select(t => t.Name).ToList(), result.Error);
    }

    public async Task<ConnectionDto> SetUserApiKeyAsync(string slug, UserApiKeyRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var userId = currentUser.RequireUserId();
        var (server, access) = await FindAsync(slug, AccessLevel.Viewer, cancellationToken);
        if (server.Connection is not { Mode: ConnectionMode.ApiKey, PerUser: true })
        {
            throw new ConflictException("This server does not take personal API keys");
        }

        if (string.IsNullOrWhiteSpace(request.ApiKey) || request.ApiKey.Length > 4096)
        {
            throw new ValidationException("Enter your API key", new Dictionary<string, string[]> { ["api_key"] = ["Enter your API key"] });
        }

        await SaveCredentialAsync(server.Id, userId, new Dictionary<string, string> { [ApiKeySecret] = request.ApiKey.Trim() }, null, cancellationToken);
        await gateway.EvictAsync(server.Slug);
        return await DtoAsync(server, access, cancellationToken);
    }

    public async Task<ConnectionDto> DisconnectAsync(string slug, CancellationToken cancellationToken = default)
    {
        var userId = currentUser.RequireUserId();
        var (server, access) = await FindAsync(slug, AccessLevel.Viewer, cancellationToken);
        var credential = await db.ServerCredentials.FirstOrDefaultAsync(c => c.ServerId == server.Id && c.UserId == userId, cancellationToken);
        if (credential is not null)
        {
            db.ServerCredentials.Remove(credential);
            await db.SaveChangesAsync(cancellationToken);
            await gateway.EvictAsync(server.Slug);
        }

        return await DtoAsync(server, access, cancellationToken);
    }

    private async Task SaveCredentialAsync(Guid serverId, Guid userId, IReadOnlyDictionary<string, string> values, DateTimeOffset? expiresAt, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var credential = await db.ServerCredentials.FirstOrDefaultAsync(c => c.ServerId == serverId && c.UserId == userId, ct);
        if (credential is null)
        {
            db.ServerCredentials.Add(new ServerCredentialEntity
            {
                ServerId = serverId,
                UserId = userId,
                SecretsProtected = secrets.Protect(values),
                ExpiresAt = expiresAt,
                CreatedAt = now,
                UpdatedAt = now,
            });
        }
        else
        {
            credential.SecretsProtected = secrets.Protect(values);
            credential.ExpiresAt = expiresAt;
            credential.UpdatedAt = now;
        }

        await db.SaveChangesAsync(ct);
    }

    private async Task<ConnectionDto> DtoAsync(ServerEntity server, AccessLevel access, CancellationToken ct)
    {
        var settings = server.Connection ?? new RemoteConnectionSettings();
        var stored = secrets.Unprotect(server.ConnectionSecretsProtected);
        var version = server.LatestVersion;
        var credential = currentUser.UserId is { } uid
            ? await db.ServerCredentials.AsNoTracking().FirstOrDefaultAsync(c => c.ServerId == server.Id && c.UserId == uid, ct)
            : null;
        var connected = credential is not null;
        var manage = access >= AccessLevel.Manager;
        return new ConnectionDto
        {
            Mode = settings.Mode,
            IsRemote = version is { IsRemote: true },
            RemoteUrl = version?.RemoteUrl,
            HeaderName = settings.HeaderName,
            HeaderPrefix = settings.HeaderPrefix,
            PerUser = settings.PerUser,
            AuthorizationEndpoint = manage ? settings.AuthorizationEndpoint : null,
            TokenEndpoint = manage ? settings.TokenEndpoint : null,
            RegistrationEndpoint = manage ? settings.RegistrationEndpoint : null,
            ClientId = manage ? settings.ClientId : null,
            AppClientId = manage ? upstream.AppClientId : null,
            Scopes = settings.Scopes,
            Resource = manage ? settings.Resource : null,
            HasApiKey = stored.ContainsKey(ApiKeySecret),
            HasClientSecret = stored.ContainsKey(ClientSecret),
            ProxyEnabled = server.GatewayEnabled,
            ProxyUrl = server.GatewayEnabled ? storeOptions.Value.GatewayUrl(server.Slug) : null,
            CanConfigure = manage,
            Credential = new UserCredentialDto(settings.RequiresUserCredential, connected, credential?.ExpiresAt),
        };
    }

    /// <summary>
    /// The connection is the source of truth for how a remote server authenticates its callers: keeps the declared
    /// <see cref="ServerEntity.AuthType"/> (catalogue badge, filters, <c>server.json</c>) in line with it.
    /// </summary>
    private static void DeclareAuth(ServerEntity server, RemoteConnectionSettings settings)
    {
        switch (settings.Mode)
        {
            case ConnectionMode.None:
                server.AuthType = AuthType.None;
                server.OAuthMetadata = null;
                break;
            case ConnectionMode.ApiKey:
                server.AuthType = AuthType.ApiKey;
                server.OAuthMetadata = null;
                break;
            default:
                server.AuthType = AuthType.OAuth2;
                server.OAuthMetadata = new OAuthResourceMetadata
                {
                    Resource = settings.Resource ?? server.LatestVersion?.RemoteUrl,
                    AuthorizationServers = server.OAuthMetadata?.AuthorizationServers ?? [],
                    ScopesSupported = settings.Scopes?.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? [],
                };
                break;
        }
    }

    private async Task<(ServerEntity Server, AccessLevel Access)> FindAsync(string slug, AccessLevel required, CancellationToken ct)
    {
        var server = await db.FindServerAsync(slug, ct);
        var access = await db.AccessAsync(await db.ViewerAsync(currentUser, ct), server, ct);
        access.Ensure(required, "Server not found");
        return (server, access);
    }

    private static Uri RemoteUrl(ServerEntity server) =>
        server.LatestVersion is { IsRemote: true, RemoteUrl: { Length: > 0 } url } && Uri.TryCreate(url, UriKind.Absolute, out var uri)
            ? uri
            : throw new ConflictException("The server has no remote URL");

    private static void Merge(Dictionary<string, string> stored, string key, string? value)
    {
        if (value is null)
        {
            return;
        }

        if (value.Length == 0)
        {
            stored.Remove(key);
        }
        else
        {
            stored[key] = value.Trim();
        }
    }

    private static void RequireUrl(Dictionary<string, string[]> errors, string field, string? value)
    {
        if (value is null || !Uri.TryCreate(value, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && !uri.IsLoopback))
        {
            errors[field] = ["An https URL is required"];
        }
    }

    private static bool IsToken(string header) => header.Length is > 0 and <= 100 && header.All(c => c is > ' ' and < (char)127 && !"()<>@,;:\\\"/[]?={}".Contains(c, StringComparison.Ordinal));

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

}

/// <summary>Client-credentials access tokens, cached per server until shortly before they expire.</summary>
internal static class ClientCredentialsCache
{
    private static readonly ConcurrentDictionary<Guid, OAuthTokens> Tokens = new();

    public static OAuthTokens? Get(Guid serverId, DateTimeOffset now) =>
        Tokens.TryGetValue(serverId, out var t) && (t.ExpiresAt is null || t.ExpiresAt > now.AddSeconds(60)) ? t : null;

    public static void Set(Guid serverId, OAuthTokens tokens) => Tokens[serverId] = tokens;

    public static void Forget(Guid serverId) => Tokens.TryRemove(serverId, out _);
}

/// <summary>On-Behalf-Of access tokens, cached per server and user until shortly before they expire.</summary>
internal static class OnBehalfOfCache
{
    private static readonly ConcurrentDictionary<(Guid Server, Guid User), (string Token, DateTimeOffset Expires)> Tokens = new();

    public static string? Get(Guid serverId, Guid userId, DateTimeOffset now) =>
        Tokens.TryGetValue((serverId, userId), out var t) && t.Expires > now.AddSeconds(60) ? t.Token : null;

    public static void Set(Guid serverId, Guid userId, string token, DateTimeOffset expires) => Tokens[(serverId, userId)] = (token, expires);

    public static void Forget(Guid serverId)
    {
        foreach (var key in Tokens.Keys.Where(k => k.Server == serverId))
        {
            Tokens.TryRemove(key, out _);
        }
    }
}

/// <summary>Recognises Microsoft Entra ID authorization servers.</summary>
internal static class ConnectionResource
{
    private static readonly string[] EntraHosts =
        ["login.microsoftonline.com", "login.microsoftonline.us", "login.partner.microsoftonline.cn", "login.chinacloudapi.cn", "login.windows.net", "sts.windows.net"];

    public static bool IsEntra(string? endpoint) =>
        Uri.TryCreate(endpoint, UriKind.Absolute, out var uri)
        && (EntraHosts.Contains(uri.IdnHost, StringComparer.OrdinalIgnoreCase) || uri.IdnHost.EndsWith(".ciamlogin.com", StringComparison.OrdinalIgnoreCase));
}

/// <summary>Builds the upstream authentication headers for a server and (optionally) a user.</summary>
internal sealed class ConnectionCredentials(
    IStoreDbContext db,
    ISecretProtector secrets,
    IRemoteConnector connector,
    IUpstreamIdentity upstream,
    IOptions<StoreOptions> storeOptions,
    TimeProvider clock) : IConnectionCredentials
{
    /// <summary>Key of the provider refresh token in <see cref="OAuthGrantEntity.UpstreamRefreshTokenProtected"/>.</summary>
    private const string UpstreamRefreshKey = "refresh_token";

    public async Task<IReadOnlyDictionary<string, string>> HeadersAsync(Guid serverId, Guid? userId, CancellationToken cancellationToken)
    {
        var server = await db.Servers.Include(s => s.Versions).FirstOrDefaultAsync(s => s.Id == serverId, cancellationToken)
            ?? throw new NotFoundException("Server not found");
        if (server.Connection is not { } settings || settings.Mode == ConnectionMode.None)
        {
            return new Dictionary<string, string>();
        }

        var shared = secrets.Unprotect(server.ConnectionSecretsProtected);
        switch (settings.Mode)
        {
            case ConnectionMode.ApiKey when !settings.PerUser:
                return Header(settings, shared.GetValueOrDefault("api_key") ?? throw new ConflictException("The shared API key is not configured"));
            case ConnectionMode.ApiKey:
            {
                var credential = await CredentialAsync(server, userId, "Add your API key for this server first", cancellationToken);
                var values = secrets.Unprotect(credential.SecretsProtected);
                return Header(settings, values.GetValueOrDefault("api_key") ?? throw new ConflictException("Add your API key for this server first"));
            }

            case ConnectionMode.OAuthClientCredentials:
            {
                var now = clock.GetUtcNow();
                var tokens = ClientCredentialsCache.Get(server.Id, now);
                if (tokens is null && settings.ClientId is null)
                {
                    UpstreamAppToken app;
                    try
                    {
                        app = await upstream.AppTokenAsync(settings.Scopes ?? string.Empty, cancellationToken);
                    }
                    catch (UpstreamException ex)
                    {
                        throw new ConflictException($"The store's application could not get a token: {ex.Message}");
                    }

                    tokens = new OAuthTokens(app.AccessToken, null, now.AddSeconds(app.ExpiresIn ?? 300));
                    ClientCredentialsCache.Set(server.Id, tokens);
                }
                else if (tokens is null)
                {
                    var form = new Dictionary<string, string> { ["grant_type"] = "client_credentials" };
                    if (settings.Scopes is { } scopes)
                    {
                        form["scope"] = scopes;
                    }

                    if (settings.Resource is { } resource)
                    {
                        form["resource"] = resource;
                    }

                    tokens = await connector.RequestTokenAsync(new Uri(settings.TokenEndpoint!), form, settings.ClientId, shared.GetValueOrDefault("client_secret"), cancellationToken);
                    ClientCredentialsCache.Set(server.Id, tokens);
                }

                return Bearer(tokens.AccessToken);
            }

            case ConnectionMode.OAuthOnBehalfOf:
                return Bearer(await OnBehalfOfAsync(server, settings, userId, cancellationToken));

            default:
                return new Dictionary<string, string>();
        }
    }

    /// <summary>
    /// Entra ID On-Behalf-Of: the user's sign-in at the store (the provider refresh token of their newest MCP client grant)
    /// gives an assertion for the store's API, exchanged for a token of the server's API. Nothing is stored per server.
    /// Personal access tokens carry no organization sign-in and cannot be exchanged.
    /// </summary>
    private async Task<string> OnBehalfOfAsync(ServerEntity server, RemoteConnectionSettings settings, Guid? userId, CancellationToken ct)
    {
        if (userId is not { } uid)
        {
            throw new ConflictException("On-Behalf-Of needs a signed-in user");
        }

        var now = clock.GetUtcNow();
        if (OnBehalfOfCache.Get(server.Id, uid, now) is { } cached)
        {
            return cached;
        }

        // Prefer the sign-in of the client that uses this server, then the user's most recent one.
        var resource = storeOptions.Value.GatewayUrl(server.Slug);
        var grant = await db.OAuthGrants
            .Where(g => g.UserId == uid && g.RevokedAt == null && g.ExpiresAt > now && g.UpstreamRefreshTokenProtected != null)
            .OrderByDescending(g => g.Resource == resource)
            .ThenByDescending(g => g.LastRefreshedAt ?? g.CreatedAt)
            .FirstOrDefaultAsync(ct)
            ?? throw new ConflictException("On-Behalf-Of needs your organization sign-in: connect to this server from your MCP client (it signs you in to the store). Personal access tokens cannot be exchanged.");
        var refreshToken = secrets.Unprotect(grant.UpstreamRefreshTokenProtected).GetValueOrDefault(UpstreamRefreshKey)
            ?? throw new ConflictException("Sign in again from your MCP client");

        UpstreamDelegation delegation;
        try
        {
            delegation = await upstream.OnBehalfOfAsync(grant.Provider, refreshToken, settings.Scopes ?? string.Empty, ct);
        }
        catch (UpstreamRejectedException ex)
        {
            throw new ConflictException($"On-Behalf-Of was refused: {ex.Message}");
        }
        catch (UpstreamException ex)
        {
            throw new ConflictException($"On-Behalf-Of failed: {ex.Message}");
        }

        if (delegation.RefreshToken != refreshToken)
        {
            grant.UpstreamRefreshTokenProtected = secrets.Protect(new Dictionary<string, string> { [UpstreamRefreshKey] = delegation.RefreshToken });
            await db.SaveChangesAsync(ct);
        }

        OnBehalfOfCache.Set(server.Id, uid, delegation.AccessToken, now.AddSeconds(delegation.ExpiresIn ?? 300));
        return delegation.AccessToken;
    }

    private async Task<ServerCredentialEntity> CredentialAsync(ServerEntity server, Guid? userId, string missing, CancellationToken ct) =>
        userId is { } uid
            ? await db.ServerCredentials.FirstOrDefaultAsync(c => c.ServerId == server.Id && c.UserId == uid, ct) ?? throw new ConflictException(missing)
            : throw new ConflictException(missing);

    private static Dictionary<string, string> Header(RemoteConnectionSettings settings, string key) =>
        new(StringComparer.OrdinalIgnoreCase) { [settings.HeaderName] = settings.HeaderPrefix + key };

    private static Dictionary<string, string> Bearer(string token) =>
        new(StringComparer.OrdinalIgnoreCase) { ["Authorization"] = "Bearer " + token };
}
