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
    TimeProvider clock) : IConnectionService
{
    internal const string CallbackPath = "/connections/callback";
    private const string ApiKeySecret = "api_key";
    private const string ClientSecret = "client_secret";
    private static readonly TimeSpan StateLifetime = TimeSpan.FromMinutes(10);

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
            case ConnectionMode.OAuthClientCredentials:
                RequireUrl(errors, "token_endpoint", settings.TokenEndpoint);
                if (settings.ClientId is null)
                {
                    errors["client_id"] = ["Required"];
                }

                if (!stored.ContainsKey(ClientSecret))
                {
                    errors["client_secret"] = ["Required for the client credentials grant"];
                }

                break;
            case ConnectionMode.OAuthUser:
                RequireUrl(errors, "authorization_endpoint", settings.AuthorizationEndpoint);
                RequireUrl(errors, "token_endpoint", settings.TokenEndpoint);
                if (settings.ClientId is null)
                {
                    errors["client_id"] = ["Required (use Discover to register a client automatically when the server supports it)"];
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

        if (settings.Mode is not (ConnectionMode.OAuthClientCredentials or ConnectionMode.OAuthUser))
        {
            stored.Remove(ClientSecret);
        }

        // Users' credentials belong to one mode / client: drop them when that changes.
        if (previous.Mode != settings.Mode || previous.ClientId != settings.ClientId || previous.TokenEndpoint != settings.TokenEndpoint || previous.PerUser != settings.PerUser)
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
        await gateway.EvictAsync(server.Slug);
        return await DtoAsync(server, access, cancellationToken);
    }

    public async Task<ConnectionDiscoveryDto> DiscoverAsync(string slug, string? registerFrom, IReadOnlyList<string> allowedOrigins, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(allowedOrigins);
        var (server, _) = await FindAsync(slug, AccessLevel.Manager, cancellationToken);
        var url = RemoteUrl(server);
        var found = await connector.DiscoverAsync(url, cancellationToken);
        var result = new ConnectionDiscoveryDto
        {
            RequiresAuth = found.RequiresAuth,
            Resource = found.Resource,
            AuthorizationServers = found.AuthorizationServers,
            AuthorizationEndpoint = found.AuthorizationEndpoint,
            TokenEndpoint = found.TokenEndpoint,
            RegistrationEndpoint = found.RegistrationEndpoint,
            ScopesSupported = found.ScopesSupported,
            Message = found.AuthorizationEndpoint is null
                ? found.RequiresAuth ? "The server requires authentication but does not advertise an OAuth authorization server: use an API key." : "The server does not advertise OAuth: it is probably open or protected by an API key."
                : null,
        };

        if (registerFrom is null)
        {
            return result;
        }

        if (found.RegistrationEndpoint is null || found.AuthorizationEndpoint is null || found.TokenEndpoint is null)
        {
            throw new ConflictException("The authorization server does not support dynamic client registration: create a client there and enter its id.");
        }

        var origins = allowedOrigins.Prepend(registerFrom).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var registration = await connector.RegisterClientAsync(
            new Uri(found.RegistrationEndpoint),
            string.Join(' ', origins.Select(o => o.TrimEnd('/') + CallbackPath)),
            $"{storeOptions.Value.MarketplaceName} ({server.Title})",
            cancellationToken);
        var stored = new Dictionary<string, string>(secrets.Unprotect(server.ConnectionSecretsProtected), StringComparer.Ordinal);
        stored.Remove(ApiKeySecret);
        if (registration.ClientSecret is { Length: > 0 } secret)
        {
            stored[ClientSecret] = secret;
        }
        else
        {
            stored.Remove(ClientSecret);
        }

        server.Connection = new RemoteConnectionSettings
        {
            Mode = ConnectionMode.OAuthUser,
            AuthorizationEndpoint = found.AuthorizationEndpoint,
            TokenEndpoint = found.TokenEndpoint,
            RegistrationEndpoint = found.RegistrationEndpoint,
            ClientId = registration.ClientId,
            Scopes = found.ScopesSupported.Count > 0 ? string.Join(' ', found.ScopesSupported) : null,
            Resource = found.Resource,
        };
        server.AuthType = AuthType.OAuth2;
        server.OAuthMetadata = new OAuthResourceMetadata
        {
            Resource = found.Resource ?? url.ToString(),
            AuthorizationServers = found.AuthorizationServers,
            ScopesSupported = found.ScopesSupported,
        };
        server.ConnectionSecretsProtected = stored.Count == 0 ? null : secrets.Protect(stored);
        var old = await db.ServerCredentials.Where(c => c.ServerId == server.Id).ToListAsync(cancellationToken);
        db.ServerCredentials.RemoveRange(old);
        server.UpdatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);
        await gateway.EvictAsync(server.Slug);
        return result with { RegisteredClientId = registration.ClientId };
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

    public async Task<AuthorizeUrlDto> AuthorizeAsync(string slug, string origin, string? returnPath, CancellationToken cancellationToken = default)
    {
        var userId = currentUser.RequireUserId();
        var (server, _) = await FindAsync(slug, AccessLevel.Viewer, cancellationToken);
        if (server.Connection is not { Mode: ConnectionMode.OAuthUser } settings || settings.AuthorizationEndpoint is null || settings.ClientId is null)
        {
            throw new ConflictException("This server is not configured for per-user OAuth");
        }

        var verifier = Base64Url(RandomNumberGenerator.GetBytes(32));
        var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var state = secrets.Protect(new Dictionary<string, string>
        {
            ["kind"] = "connection-oauth",
            ["server"] = server.Id.ToString(),
            ["user"] = userId.ToString(),
            ["verifier"] = verifier,
            ["origin"] = origin.TrimEnd('/'),
            ["return"] = SafePath(returnPath) ?? $"/servers/{server.Slug}?tab=connection",
            ["expires"] = clock.GetUtcNow().Add(StateLifetime).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture),
        });
        var query = new Dictionary<string, string?>
        {
            ["response_type"] = "code",
            ["client_id"] = settings.ClientId,
            ["redirect_uri"] = origin.TrimEnd('/') + CallbackPath,
            ["scope"] = settings.Scopes,
            ["state"] = state,
            ["code_challenge"] = challenge,
            ["code_challenge_method"] = "S256",
            ["resource"] = ConnectionResource.For(settings, server),
        };
        var separator = settings.AuthorizationEndpoint.Contains('?', StringComparison.Ordinal) ? "&" : "?";
        var qs = string.Join('&', query.Where(p => !string.IsNullOrEmpty(p.Value)).Select(p => $"{Uri.EscapeDataString(p.Key)}={Uri.EscapeDataString(p.Value!)}"));
        return new AuthorizeUrlDto(settings.AuthorizationEndpoint + separator + qs);
    }

    public async Task<string> CompleteAuthorizationAsync(string code, string state, CancellationToken cancellationToken = default)
    {
        var userId = currentUser.RequireUserId();
        IReadOnlyDictionary<string, string> data;
        try
        {
            data = secrets.Unprotect(state);
        }
        catch (CryptographicException)
        {
            throw Invalid("state", "Invalid or tampered state");
        }

        if (data.GetValueOrDefault("kind") != "connection-oauth"
            || !Guid.TryParse(data.GetValueOrDefault("server"), out var serverId)
            || !long.TryParse(data.GetValueOrDefault("expires"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var expires))
        {
            throw Invalid("state", "Invalid state");
        }

        if (data.GetValueOrDefault("user") != userId.ToString())
        {
            throw new ForbiddenException("This authorization was started by another user");
        }

        if (DateTimeOffset.FromUnixTimeSeconds(expires) < clock.GetUtcNow())
        {
            throw Invalid("state", "The authorization took too long; start again");
        }

        var server = await db.Servers.Include(s => s.Versions).FirstOrDefaultAsync(s => s.Id == serverId, cancellationToken)
            ?? throw new NotFoundException("Server not found");
        if (server.Connection is not { Mode: ConnectionMode.OAuthUser, TokenEndpoint: { } tokenEndpoint } settings)
        {
            throw new ConflictException("The server is no longer configured for per-user OAuth");
        }

        var clientSecret = secrets.Unprotect(server.ConnectionSecretsProtected).GetValueOrDefault(ClientSecret);
        var form = new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["redirect_uri"] = data["origin"] + CallbackPath,
            ["code_verifier"] = data["verifier"],
        };
        if (ConnectionResource.For(settings, server) is { } resource)
        {
            form["resource"] = resource;
        }

        var tokens = await connector.RequestTokenAsync(new Uri(tokenEndpoint), form, settings.ClientId, clientSecret, cancellationToken);
        var values = new Dictionary<string, string> { ["access_token"] = tokens.AccessToken };
        if (tokens.RefreshToken is { Length: > 0 } refresh)
        {
            values["refresh_token"] = refresh;
        }

        await SaveCredentialAsync(server.Id, userId, values, tokens.ExpiresAt, cancellationToken);
        await gateway.EvictAsync(server.Slug);
        var back = data["return"];
        return back + (back.Contains('?', StringComparison.Ordinal) ? "&" : "?") + "connected=1";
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
        var connected = credential is not null && (settings.Mode != ConnectionMode.OAuthUser
            || credential.ExpiresAt is null || credential.ExpiresAt > clock.GetUtcNow()
            || secrets.Unprotect(credential.SecretsProtected).ContainsKey("refresh_token"));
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
            Scopes = settings.Scopes,
            Resource = manage ? settings.Resource : null,
            HasApiKey = stored.ContainsKey(ApiKeySecret),
            HasClientSecret = stored.ContainsKey(ClientSecret),
            ProxyEnabled = server.GatewayEnabled,
            ProxyUrl = server.GatewayEnabled ? storeOptions.Value.GatewayUrl(server.Slug) : null,
            RedirectUri = storeOptions.Value.FrontendBase + CallbackPath,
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

    private static string? SafePath(string? path) => path is { Length: > 1 } p && p.StartsWith('/') && !p.StartsWith("//", StringComparison.Ordinal) ? p : null;

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static ValidationException Invalid(string field, string message) => new(message, new Dictionary<string, string[]> { [field] = [message] });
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

/// <summary>The RFC 8707 <c>resource</c> sent with per-user OAuth requests.</summary>
internal static class ConnectionResource
{
    /// <summary>
    /// Microsoft Entra ID authorization hosts. Entra derives the audience from the scopes and refuses a <c>resource</c>
    /// that does not match them (AADSTS9010010), so the server URL is never sent there by default.
    /// </summary>
    private static readonly string[] EntraHosts =
        ["login.microsoftonline.com", "login.microsoftonline.us", "login.partner.microsoftonline.cn", "login.chinacloudapi.cn", "login.windows.net"];

    /// <summary>The configured resource; otherwise the server URL, except for Entra ID (resource comes from the scopes).</summary>
    public static string? For(RemoteConnectionSettings settings, ServerEntity server) =>
        settings.Resource ?? (IsEntra(settings.AuthorizationEndpoint) || IsEntra(settings.TokenEndpoint) ? null : server.LatestVersion?.RemoteUrl);

    public static bool IsEntra(string? endpoint) =>
        Uri.TryCreate(endpoint, UriKind.Absolute, out var uri)
        && (EntraHosts.Contains(uri.IdnHost, StringComparer.OrdinalIgnoreCase) || uri.IdnHost.EndsWith(".ciamlogin.com", StringComparison.OrdinalIgnoreCase));
}

/// <summary>Builds the upstream authentication headers for a server and (optionally) a user.</summary>
internal sealed class ConnectionCredentials(IStoreDbContext db, ISecretProtector secrets, IRemoteConnector connector, TimeProvider clock) : IConnectionCredentials
{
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
                if (tokens is null)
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

            case ConnectionMode.OAuthUser:
            {
                var credential = await CredentialAsync(server, userId, "Connect your account to this server first", cancellationToken);
                var values = secrets.Unprotect(credential.SecretsProtected);
                if (credential.ExpiresAt is { } expiresAt && expiresAt <= clock.GetUtcNow().AddSeconds(60))
                {
                    if (values.GetValueOrDefault("refresh_token") is not { } refresh)
                    {
                        throw new ConflictException("Your connection expired: connect your account again");
                    }

                    var form = new Dictionary<string, string> { ["grant_type"] = "refresh_token", ["refresh_token"] = refresh };
                    if (ConnectionResource.For(settings, server) is { } resource)
                    {
                        form["resource"] = resource;
                    }

                    OAuthTokens tokens;
                    try
                    {
                        tokens = await connector.RequestTokenAsync(new Uri(settings.TokenEndpoint!), form, settings.ClientId, shared.GetValueOrDefault("client_secret"), cancellationToken);
                    }
                    catch (UpstreamException)
                    {
                        throw new ConflictException("Your connection could not be renewed: connect your account again");
                    }

                    var updated = new Dictionary<string, string> { ["access_token"] = tokens.AccessToken, ["refresh_token"] = tokens.RefreshToken ?? refresh };
                    credential.SecretsProtected = secrets.Protect(updated);
                    credential.ExpiresAt = tokens.ExpiresAt;
                    credential.UpdatedAt = clock.GetUtcNow();
                    await db.SaveChangesAsync(cancellationToken);
                    return Bearer(tokens.AccessToken);
                }

                return Bearer(values.GetValueOrDefault("access_token") ?? throw new ConflictException("Connect your account to this server first"));
            }

            default:
                return new Dictionary<string, string>();
        }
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
