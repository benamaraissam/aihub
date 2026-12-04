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
using Microsoft.Extensions.Logging;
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
    private const string TokenExchangeGrant = "urn:ietf:params:oauth:grant-type:token-exchange";

    /// <summary>No method given: Entra ID (or no endpoints at all) → On-Behalf-Of with the store's app, else a per-user authorization.</summary>
    private static UserTokenMethod AutoMethod(RemoteConnectionSettings settings) =>
        (settings.AuthorizationEndpoint is null && settings.TokenEndpoint is null)
        || ConnectionResource.IsEntra(settings.TokenEndpoint) || ConnectionResource.IsEntra(settings.AuthorizationEndpoint)
            ? UserTokenMethod.OnBehalfOf
            : UserTokenMethod.Authorization;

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
        var mode = request.Mode == ConnectionMode.OAuthOnBehalfOf ? ConnectionMode.OAuthUser : request.Mode;
        var settings = new RemoteConnectionSettings
        {
            Mode = mode,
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
        if (settings.Mode == ConnectionMode.OAuthUser)
        {
            var method = request.Mode == ConnectionMode.OAuthOnBehalfOf ? UserTokenMethod.OnBehalfOf : request.UserMethod ?? AutoMethod(settings);
            settings = settings with { UserMethod = method };
            if (method == UserTokenMethod.OnBehalfOf)
            {
                // The middle tier is the store's own sign-in app (AuthProviders:*): only the downstream scope is needed.
                settings = settings with { AuthorizationEndpoint = null, TokenEndpoint = null, RegistrationEndpoint = null, ClientId = null, Resource = null };
            }
            else if (settings.ClientId is not null && settings.ClientId == previous.ClientId && previous.ClientRegistered && settings.RegistrationEndpoint == previous.RegistrationEndpoint)
            {
                settings = settings with { ClientRegistered = true };
            }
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
            case ConnectionMode.OAuthUser when settings.UserMethod == UserTokenMethod.OnBehalfOf:
                if (settings.Scopes is null)
                {
                    errors["scopes"] = ["Enter the scope of the server's API, e.g. api://<application-id>/.default"];
                }

                break;
            case ConnectionMode.OAuthUser when settings.UserMethod == UserTokenMethod.TokenExchange:
                RequireUrl(errors, "token_endpoint", settings.TokenEndpoint);
                if (settings.ClientId is null && settings.RegistrationEndpoint is null)
                {
                    errors["client_id"] = ["Enter the client id the authorization server gave the store for token exchange"];
                }

                break;
            case ConnectionMode.OAuthUser:
                RequireUrl(errors, "authorization_endpoint", settings.AuthorizationEndpoint);
                RequireUrl(errors, "token_endpoint", settings.TokenEndpoint);
                if (settings.ClientId is null && settings.RegistrationEndpoint is null)
                {
                    errors["client_id"] = [$"Enter the client id registered for the store at the server's authorization server (redirect URI {UserConnectionFlow.CallbackUrl(storeOptions.Value)}), or its registration endpoint"];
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

        var ownClient = settings.Mode == ConnectionMode.OAuthClientCredentials
            || (settings.Mode == ConnectionMode.OAuthUser && settings.UserMethod != UserTokenMethod.OnBehalfOf);
        if (!ownClient || settings.ClientId is null)
        {
            stored.Remove(ClientSecret);
        }

        // No client id but a registration endpoint: the store registers itself (RFC 7591), once.
        if (ownClient && settings.Mode == ConnectionMode.OAuthUser && settings.ClientId is null && settings.RegistrationEndpoint is { } registration)
        {
            OAuthClientRegistration registered;
            try
            {
                registered = await connector.RegisterClientAsync(new Uri(registration), UserConnectionFlow.CallbackUrl(storeOptions.Value), $"{storeOptions.Value.AppName} ({server.Title})", cancellationToken);
            }
            catch (UpstreamException ex)
            {
                throw new ValidationException($"Automatic client registration failed: {ex.Message}", new Dictionary<string, string[]> { ["client_id"] = [$"Automatic registration failed ({ex.Message}): enter a client id"] });
            }

            settings = settings with { ClientId = registered.ClientId, ClientRegistered = true };
            if (registered.ClientSecret is { Length: > 0 } registeredSecret)
            {
                stored[ClientSecret] = registeredSecret;
            }
        }

        // Users' credentials belong to one mode / method / client: drop them when that changes.
        if (previous.Mode != settings.Mode || previous.PerUser != settings.PerUser || previous.Method != settings.Method
            || previous.ClientId != settings.ClientId || previous.TokenEndpoint != settings.TokenEndpoint)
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
        var grants = found.GrantTypesSupported;

        // RFC 8414: no grant_types_supported means authorization_code (and implicit).
        bool Supports(string grant) => grants.Count == 0 ? grant == "authorization_code" : grants.Contains(grant, StringComparer.Ordinal);
        var trusted = upstream.IsProviderIssuer(found.Issuer) || found.AuthorizationServers.Any(upstream.IsProviderIssuer);
        UserTokenMethod? method = entra && (trusted || found.Issuer is null) ? UserTokenMethod.OnBehalfOf
            : found.TokenEndpoint is not null && trusted && Supports(TokenExchangeGrant) ? UserTokenMethod.TokenExchange
            : found is { AuthorizationEndpoint: not null, TokenEndpoint: not null } && Supports("authorization_code") ? UserTokenMethod.Authorization
            : null;
        var mode = method is not null ? ConnectionMode.OAuthUser
            : found.TokenEndpoint is not null && (grants.Count == 0 || Supports("client_credentials")) ? ConnectionMode.OAuthClientCredentials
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
            GrantTypesSupported = grants,
            SuggestedMode = mode,
            SuggestedUserMethod = method,
            Message = (mode, method) switch
            {
                (_, UserTokenMethod.OnBehalfOf) => found.ScopesSupported.Count > 0
                    ? "Protected by your Microsoft Entra ID: the store acts as each user with On-Behalf-Of, no extra step for users."
                    : "Protected by your Microsoft Entra ID: act as each user (On-Behalf-Of) and enter the scope of its API (api://<application-id>/.default).",
                (_, UserTokenMethod.TokenExchange) => "Its authorization server trusts the store's sign-in: the store acts as each user by token exchange, no extra step for users. Enter the client id it gave the store.",
                (_, UserTokenMethod.Authorization) => found.RegistrationEndpoint is not null
                    ? "OAuth authorization server found: the store acts as each user; each user authorizes once (during the sign-in from their MCP client). The store registers itself automatically, or enter a client id."
                    : $"OAuth authorization server found: the store acts as each user; each user authorizes once. Register the store there with the redirect URI {UserConnectionFlow.CallbackUrl(storeOptions.Value)} and enter its client id.",
                (ConnectionMode.OAuthClientCredentials, _) => "OAuth authorization server for service accounts only (client credentials): every user shares one identity.",
                (ConnectionMode.ApiKey, _) => "The server requires authentication but does not say how. If it is protected by Microsoft Entra ID, act as each user (On-Behalf-Of) and enter the scope of its API (api://<application-id>/.default); otherwise use an API key or a service account.",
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
        var account = credential is not null && settings.Method == UserTokenMethod.Authorization
            ? secrets.Unprotect(credential.SecretsProtected).GetValueOrDefault(UserTokens.Account)
            : null;
        var manage = access >= AccessLevel.Manager;
        return new ConnectionDto
        {
            Mode = settings.ActsAsUser ? ConnectionMode.OAuthUser : settings.Mode,
            IsRemote = version is { IsRemote: true },
            RemoteUrl = version?.RemoteUrl,
            HeaderName = settings.HeaderName,
            HeaderPrefix = settings.HeaderPrefix,
            PerUser = settings.PerUser,
            UserMethod = settings.Method,
            AuthorizationEndpoint = manage ? settings.AuthorizationEndpoint : null,
            TokenEndpoint = manage ? settings.TokenEndpoint : null,
            RegistrationEndpoint = manage ? settings.RegistrationEndpoint : null,
            RedirectUri = manage ? UserConnectionFlow.CallbackUrl(storeOptions.Value) : null,
            ClientRegistered = manage && settings.ClientRegistered,
            ClientId = manage ? settings.ClientId : null,
            AppClientId = manage ? upstream.AppClientId : null,
            Scopes = settings.Scopes,
            Resource = manage ? settings.Resource : null,
            HasApiKey = stored.ContainsKey(ApiKeySecret),
            HasClientSecret = stored.ContainsKey(ClientSecret),
            ProxyEnabled = server.GatewayEnabled,
            ProxyUrl = server.GatewayEnabled ? storeOptions.Value.GatewayUrl(server.Slug) : null,
            CanConfigure = manage,
            Credential = new UserCredentialDto(settings.RequiresUserCredential, connected, credential?.ExpiresAt, account),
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
internal sealed partial class ConnectionCredentials(
    IStoreDbContext db,
    ISecretProtector secrets,
    IRemoteConnector connector,
    IUpstreamIdentity upstream,
    IOptions<StoreOptions> storeOptions,
    TimeProvider clock,
    ILogger<ConnectionCredentials> logger) : IConnectionCredentials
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
            case ConnectionMode.OAuthUser:
                return Bearer(settings.Method switch
                {
                    UserTokenMethod.TokenExchange => await TokenExchangeAsync(server, settings, shared, userId, cancellationToken),
                    UserTokenMethod.Authorization => await AuthorizedTokenAsync(server, settings, shared, userId, cancellationToken),
                    _ => await OnBehalfOfAsync(server, settings, userId, cancellationToken),
                });

            default:
                return new Dictionary<string, string>();
        }
    }

    /// <summary>
    /// Entra ID On-Behalf-Of: the token the caller presented to the gateway when it is one of the store's API, else the
    /// user's sign-in at the store (the provider refresh token of an MCP client grant or of the website), gives an
    /// assertion for the store's API, exchanged for a token of the server's API. Nothing is stored per server.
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

        if (await CallerOnBehalfOfAsync(server, settings, uid, now, ct) is { } direct)
        {
            OnBehalfOfCache.Set(server.Id, uid, direct.AccessToken, now.AddSeconds(direct.ExpiresIn ?? 300));
            return direct.AccessToken;
        }

        var signIn = await ProviderSignInAsync(server, uid, "On-Behalf-Of", ct);
        LogAssertionSource(logger, "On-Behalf-Of", server.Slug, uid, signIn.Source, signIn.Provider, settings.Scopes ?? string.Empty);
        UpstreamDelegation delegation;
        try
        {
            delegation = await upstream.OnBehalfOfAsync(signIn.Provider, signIn.RefreshToken, settings.Scopes ?? string.Empty, ct);
        }
        catch (UpstreamSignInException ex)
        {
            throw await SignInAgainAsync(server, signIn, ex, ct);
        }
        catch (UpstreamRejectedException ex)
        {
            LogFailed(logger, "On-Behalf-Of", server.Slug, uid, signIn.Source, ex.Message);
            throw new ConflictException($"On-Behalf-Of was refused: {ex.Message}");
        }
        catch (UpstreamException ex)
        {
            LogFailed(logger, "On-Behalf-Of", server.Slug, uid, signIn.Source, ex.Message);
            throw new ConflictException($"On-Behalf-Of failed: {ex.Message}");
        }

        await KeepRefreshTokenAsync(signIn, delegation.RefreshToken, ct);
        OnBehalfOfCache.Set(server.Id, uid, delegation.AccessToken, now.AddSeconds(delegation.ExpiresIn ?? 300));
        return delegation.AccessToken;
    }

    /// <summary>
    /// On-Behalf-Of from the token the caller of this gateway request presented (a client app with its own registration
    /// and a permission on the store's API): nothing stored is needed. <c>null</c> when there is none, it belongs to
    /// another user, it has expired, or its provider cannot exchange it; then the stored sign-ins are used.
    /// </summary>
    private async Task<UpstreamOnBehalfOf?> CallerOnBehalfOfAsync(ServerEntity server, RemoteConnectionSettings settings, Guid uid, DateTimeOffset now, CancellationToken ct)
    {
        if (GatewayCaller.Current is not { } caller)
        {
            return null;
        }

        if (caller.UserId != uid || caller.ExpiresAt <= now)
        {
            LogCallerTokenSkipped(logger, server.Slug, uid, caller.UserId != uid ? "it belongs to another user" : "it has expired");
            return null;
        }

        try
        {
            var direct = await upstream.OnBehalfOfCallerAsync(caller.Provider, caller.AccessToken, settings.Scopes ?? string.Empty, ct);
            if (direct is not null)
            {
                LogAssertionSource(logger, "On-Behalf-Of", server.Slug, uid, "caller's own token", caller.Provider, settings.Scopes ?? string.Empty);
            }

            return direct;
        }
        catch (UpstreamRejectedException ex)
        {
            LogFailed(logger, "On-Behalf-Of", server.Slug, uid, "caller's own token", ex.Message);
            throw new ConflictException($"On-Behalf-Of was refused: {ex.Message}");
        }
        catch (UpstreamException ex)
        {
            LogFailed(logger, "On-Behalf-Of", server.Slug, uid, "caller's own token", ex.Message);
            throw new ConflictException($"On-Behalf-Of failed: {ex.Message}");
        }
    }

    /// <summary>
    /// RFC 8693 token exchange: the user's current token at their store sign-in provider (from the provider refresh token
    /// of their MCP client grant) is exchanged at the server's authorization server, which trusts that provider.
    /// </summary>
    private async Task<string> TokenExchangeAsync(ServerEntity server, RemoteConnectionSettings settings, IReadOnlyDictionary<string, string> shared, Guid? userId, CancellationToken ct)
    {
        if (userId is not { } uid)
        {
            throw new ConflictException("Token exchange needs a signed-in user");
        }

        var now = clock.GetUtcNow();
        if (OnBehalfOfCache.Get(server.Id, uid, now) is { } cached)
        {
            return cached;
        }

        var signIn = await ProviderSignInAsync(server, uid, "Token exchange", ct);
        LogAssertionSource(logger, "Token exchange", server.Slug, uid, signIn.Source, signIn.Provider, settings.Scopes ?? string.Empty);
        UpstreamSubjectToken subject;
        try
        {
            subject = await upstream.SubjectTokenAsync(signIn.Provider, signIn.RefreshToken, ct);
        }
        catch (UpstreamSignInException ex)
        {
            throw await SignInAgainAsync(server, signIn, ex, ct);
        }
        catch (UpstreamException ex)
        {
            LogFailed(logger, "Token exchange", server.Slug, uid, signIn.Source, ex.Message);
            throw new ConflictException($"Token exchange failed: {ex.Message}");
        }

        await KeepRefreshTokenAsync(signIn, subject.RefreshToken, ct);
        var form = new Dictionary<string, string>
        {
            ["grant_type"] = "urn:ietf:params:oauth:grant-type:token-exchange",
            ["subject_token"] = subject.AccessToken,
            ["subject_token_type"] = "urn:ietf:params:oauth:token-type:access_token",
            ["requested_token_type"] = "urn:ietf:params:oauth:token-type:access_token",
        };
        if (settings.Scopes is { } scopes)
        {
            form["scope"] = scopes;
        }

        if (UserTokens.Resource(server, settings) is { } resource)
        {
            form["resource"] = resource;
        }

        OAuthTokens tokens;
        try
        {
            tokens = await connector.RequestTokenAsync(new Uri(settings.TokenEndpoint!), form, settings.ClientId, shared.GetValueOrDefault("client_secret"), ct);
        }
        catch (UpstreamException ex)
        {
            LogFailed(logger, "Token exchange", server.Slug, uid, "server's authorization server", ex.Message);
            throw new ConflictException($"Token exchange was refused: {ex.Message}");
        }

        OnBehalfOfCache.Set(server.Id, uid, tokens.AccessToken, tokens.ExpiresAt ?? now.AddSeconds(300));
        return tokens.AccessToken;
    }

    /// <summary>
    /// Per-user authorization: the user's stored token, refreshed (one refresh at a time, refresh tokens rotate) shortly
    /// before it expires. Not connected (or no longer renewable): a 409 that says where to connect.
    /// </summary>
    private async Task<string> AuthorizedTokenAsync(ServerEntity server, RemoteConnectionSettings settings, IReadOnlyDictionary<string, string> shared, Guid? userId, CancellationToken ct)
    {
        var page = $"{storeOptions.Value.FrontendBase}/servers/{server.Slug}";
        if (userId is not { } uid)
        {
            throw new AccountNotConnectedException($"Connect your account to {server.Title} first: {page}");
        }

        var credential = await db.ServerCredentials.AsNoTracking().FirstOrDefaultAsync(c => c.ServerId == server.Id && c.UserId == uid, ct)
            ?? throw new AccountNotConnectedException($"Connect your account to {server.Title} first: sign in again from your MCP client, or open {page}");
        var values = secrets.Unprotect(credential.SecretsProtected);
        if (credential.ExpiresAt is null || credential.ExpiresAt > clock.GetUtcNow().AddSeconds(60))
        {
            return values.GetValueOrDefault(UserTokens.AccessToken) ?? throw new AccountNotConnectedException($"Connect your account to {server.Title} again: {page}");
        }

        var gate = UserTokens.Lock(server.Id, uid);
        await gate.WaitAsync(ct);
        try
        {
            // Another request may have refreshed it meanwhile.
            credential = await db.ServerCredentials.AsNoTracking().FirstOrDefaultAsync(c => c.ServerId == server.Id && c.UserId == uid, ct)
                ?? throw new AccountNotConnectedException($"Connect your account to {server.Title} first: {page}");
            values = secrets.Unprotect(credential.SecretsProtected);
            if (credential.ExpiresAt is null || credential.ExpiresAt > clock.GetUtcNow().AddSeconds(60))
            {
                return values[UserTokens.AccessToken];
            }

            if (values.GetValueOrDefault(UserTokens.RefreshToken) is not { } refresh || settings.TokenEndpoint is null)
            {
                await db.ServerCredentials.Where(c => c.ServerId == server.Id && c.UserId == uid).ExecuteDeleteAsync(ct);
                throw new AccountNotConnectedException($"Your connection to {server.Title} expired: connect your account again at {page}");
            }

            var form = new Dictionary<string, string> { ["grant_type"] = "refresh_token", ["refresh_token"] = refresh };
            if (UserTokens.Resource(server, settings) is { } resource)
            {
                form["resource"] = resource;
            }

            OAuthTokens tokens;
            try
            {
                tokens = await connector.RequestTokenAsync(new Uri(settings.TokenEndpoint), form, settings.ClientId, shared.GetValueOrDefault("client_secret"), ct);
            }
            catch (UpstreamException ex)
            {
                if (ex.Rejected)
                {
                    // Revoked or expired at the server's authorization server: forget it, the next sign-in asks again.
                    await db.ServerCredentials.Where(c => c.ServerId == server.Id && c.UserId == uid).ExecuteDeleteAsync(ct);
                    throw new AccountNotConnectedException($"Your connection to {server.Title} could not be renewed: connect your account again at {page}");
                }

                throw new ConflictException($"Your connection to {server.Title} could not be renewed right now: {ex.Message}");
            }

            await UserTokens.SaveAsync(db, secrets, clock, server.Id, uid, tokens, refresh, ct);
            return tokens.AccessToken;
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// The user's renewable sign-in at their provider: the MCP client grant of this server first, then the most recent of
    /// their MCP client grants and their website sign-in (kept at every website sign-in, see <see cref="ProviderSignInEntity"/>).
    /// </summary>
    private async Task<StoredSignIn> ProviderSignInAsync(ServerEntity server, Guid uid, string method, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var resource = storeOptions.Value.GatewayUrl(server.Slug);
        var grant = await db.OAuthGrants
            .Where(g => g.UserId == uid && g.RevokedAt == null && g.ExpiresAt > now && g.UpstreamRefreshTokenProtected != null)
            .OrderByDescending(g => g.Resource == resource)
            .ThenByDescending(g => g.LastRefreshedAt ?? g.CreatedAt)
            .FirstOrDefaultAsync(ct);
        var web = await db.ProviderSignIns.Where(s => s.UserId == uid).OrderByDescending(s => s.UpdatedAt).FirstOrDefaultAsync(ct);
        if (grant is not null && (web is null || grant.Resource == resource || (grant.LastRefreshedAt ?? grant.CreatedAt) >= web.UpdatedAt)
            && secrets.Unprotect(grant.UpstreamRefreshTokenProtected).GetValueOrDefault(UpstreamRefreshKey) is { } fromClient)
        {
            return new StoredSignIn(grant.Provider, fromClient, grant, null, grant.Resource == resource ? "MCP client sign-in for this server" : "MCP client sign-in for another resource");
        }

        if (web is not null && secrets.Unprotect(web.RefreshTokenProtected).GetValueOrDefault(UpstreamRefreshKey) is { } fromWebsite)
        {
            return new StoredSignIn(web.Provider, fromWebsite, null, web, "website sign-in");
        }

        LogNoSignIn(logger, method, server.Slug, uid, GatewayCaller.Current is not null);
        throw new ConflictException($"{method} needs your organization sign-in: sign out of the store website and sign in again, or connect to this server from your MCP client. Personal access tokens cannot be exchanged.");
    }

    /// <summary>A stored sign-in the provider refused to renew: the website one is dropped, the user must sign in again.</summary>
    private async Task<AccountNotConnectedException> SignInAgainAsync(ServerEntity server, StoredSignIn signIn, UpstreamSignInException ex, CancellationToken ct)
    {
        LogSignInNotRenewed(logger, server.Slug, signIn.Source, signIn.Provider, ex.Message);
        if (signIn.Web is { } web)
        {
            db.ProviderSignIns.Remove(web);
            await db.SaveChangesAsync(ct);
        }

        var where = signIn.Web is not null ? "sign out of the store website and sign in again" : "sign in again from your MCP client";
        return new AccountNotConnectedException($"Your organization sign-in could not be renewed ({ex.Message}): {where}.");
    }

    private async Task KeepRefreshTokenAsync(StoredSignIn signIn, string current, CancellationToken ct)
    {
        if (current == signIn.RefreshToken)
        {
            return;
        }

        var value = secrets.Protect(new Dictionary<string, string> { [UpstreamRefreshKey] = current });
        if (signIn.Grant is { } grant)
        {
            grant.UpstreamRefreshTokenProtected = value;
        }
        else if (signIn.Web is { } web)
        {
            web.RefreshTokenProtected = value;
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>A renewable sign-in: from an MCP client grant or from the website.</summary>
    private sealed record StoredSignIn(string Provider, string RefreshToken, OAuthGrantEntity? Grant, ProviderSignInEntity? Web, string Source);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Method} for gateway server {Slug}, user {UserId}: assertion from the {Source} (provider {Provider}), scope '{Scope}'")]
    private static partial void LogAssertionSource(ILogger logger, string method, string slug, Guid userId, string source, string provider, string scope);

    [LoggerMessage(Level = LogLevel.Information, Message = "On-Behalf-Of for gateway server {Slug}, user {UserId}: the caller's token is not used because {Reason}")]
    private static partial void LogCallerTokenSkipped(ILogger logger, string slug, Guid userId, string reason);

    [LoggerMessage(Level = LogLevel.Warning, Message = "{Method} for gateway server {Slug}, user {UserId}: no organization sign-in to exchange (caller provider token on this request: {HasCallerToken}; no MCP client grant; no website sign-in)")]
    private static partial void LogNoSignIn(ILogger logger, string method, string slug, Guid userId, bool hasCallerToken);

    [LoggerMessage(Level = LogLevel.Warning, Message = "{Method} for gateway server {Slug}, user {UserId} failed (assertion from the {Source}): {Error}")]
    private static partial void LogFailed(ILogger logger, string method, string slug, Guid userId, string source, string error);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Gateway server {Slug}: the {Source} at {Provider} could not be renewed ({Error}); the user must sign in again")]
    private static partial void LogSignInNotRenewed(ILogger logger, string slug, string source, string provider, string error);

    private async Task<ServerCredentialEntity> CredentialAsync(ServerEntity server, Guid? userId, string missing, CancellationToken ct) =>
        userId is { } uid
            ? await db.ServerCredentials.FirstOrDefaultAsync(c => c.ServerId == server.Id && c.UserId == uid, ct) ?? throw new ConflictException(missing)
            : throw new ConflictException(missing);

    private static Dictionary<string, string> Header(RemoteConnectionSettings settings, string key) =>
        new(StringComparer.OrdinalIgnoreCase) { [settings.HeaderName] = settings.HeaderPrefix + key };

    private static Dictionary<string, string> Bearer(string token) =>
        new(StringComparer.OrdinalIgnoreCase) { ["Authorization"] = "Bearer " + token };
}
