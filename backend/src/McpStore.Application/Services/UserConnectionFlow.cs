using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using McpStore.Application.Abstractions;
using McpStore.Application.Access;
using McpStore.Application.DTOs;
using McpStore.Application.Exceptions;
using McpStore.Application.Interfaces;
using McpStore.Application.OAuth;
using McpStore.Application.Options;
using McpStore.Domain.Entities;
using McpStore.Domain.Enums;
using McpStore.Domain.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace McpStore.Application.Services;

/// <summary>
/// The one-time authorization of each user at a server's own authorization server (<see cref="UserTokenMethod.Authorization"/>):
/// authorization code + PKCE with the store as the client, redirect URI <c>{PublicUrl}/oauth/upstream/callback</c>.
/// Two ways in:
/// <list type="bullet">
/// <item>chained into the store sign-in of an MCP client for that server's gateway endpoint, right after the user signed
/// in (bound to the same browser by the sign-in cookie), then back to the client;</item>
/// <item>from the store's web app ("Connect my account"): the callback relays the code to the web app, which completes it
/// with the signed-in user's token, so nobody can attach their own account to someone else.</item>
/// </list>
/// Tokens are stored encrypted per user (<see cref="ServerCredentialEntity"/>) and refreshed by the gateway.
/// </summary>
internal sealed partial class UserConnectionFlow(
    IStoreDbContext db,
    ICurrentUser currentUser,
    ISecretProtector secrets,
    IRemoteConnector connector,
    IGatewayRuntime gateway,
    IOptions<StoreOptions> storeOptions,
    TimeProvider clock,
    ILogger<UserConnectionFlow> logger) : IUserConnectionFlow
{
    public const string CallbackPath = "/oauth/upstream/callback";
    private const string ChainedKind = "upstream-chained";
    private const string WebKind = "upstream-connect";

    /// <summary>Time the user has to authorize at the server's authorization server.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    public static string CallbackUrl(StoreOptions store)
    {
        ArgumentNullException.ThrowIfNull(store);
        return store.PublicBase + CallbackPath;
    }

    private StoreOptions Store => storeOptions.Value;

    public async Task<Uri?> ChainAsync(UserEntity user, string resource, string browserBindingHash, Uri clientRedirect, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(clientRedirect);
        if (await ServerToConnectAsync(user, resource, cancellationToken) is not { } server || server.Connection is not { } settings)
        {
            return null;
        }

        var verifier = Pkce.NewVerifier();
        var state = Seal(new Dictionary<string, string>
        {
            [Keys.Kind] = ChainedKind,
            [Keys.Server] = server.Id.ToString(),
            [Keys.User] = user.Id.ToString(),
            [Keys.Verifier] = verifier,
            [Keys.Binding] = browserBindingHash,
            [Keys.Next] = clientRedirect.AbsoluteUri,
        });
        LogChained(logger, server.Slug, user.Id);
        return AuthorizeUrl(server, settings, state, verifier);
    }

    public async Task<bool> NeedsConnectionAsync(UserEntity user, string resource, CancellationToken cancellationToken) =>
        await ServerToConnectAsync(user, resource, cancellationToken) is not null;

    /// <summary>
    /// The gateway server of <paramref name="resource"/> when it acts as each user by authorization, the user can see it
    /// and has no usable token for it yet.
    /// </summary>
    private async Task<ServerEntity?> ServerToConnectAsync(UserEntity user, string resource, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(user);
        var prefix = Store.PublicBase + "/gateway/";
        if (!resource.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || !resource.EndsWith("/mcp", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var slug = resource[prefix.Length..^"/mcp".Length];
        var server = await db.Servers.Include(s => s.Versions).FirstOrDefaultAsync(s => s.Slug == slug, ct);
        if (server?.Connection is not { Method: UserTokenMethod.Authorization } || !server.GatewayEnabled)
        {
            return null;
        }

        var teams = await db.TeamMembers.Where(m => m.UserId == user.Id).Select(m => m.TeamId).ToListAsync(ct);
        if (await db.AccessAsync(new Viewer(user.Id, user.IsAdmin, teams), server, ct) < AccessLevel.Viewer)
        {
            return null;
        }

        return await HasUsableCredentialAsync(server.Id, user.Id, ct) ? null : server;
    }

    public async Task<Uri> CallbackAsync(UpstreamCallback callback, string? browserBinding, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(callback);
        var state = Open(callback.State, ChainedKind, WebKind)
            ?? throw OAuthException.InvalidRequest("Invalid or expired connection state. Start again from your application or the store.");
        if (state[Keys.Kind] == WebKind)
        {
            // Relayed to the web app, which completes it with the signed-in user's token.
            return AuthorizationResponse.Build($"{Store.FrontendBase}/connections/callback", new Dictionary<string, string?>
            {
                ["code"] = callback.Code,
                ["state"] = callback.State,
                ["error"] = callback.Error,
                ["error_description"] = callback.ErrorDescription,
            });
        }

        // Chained: the browser that signed in to the store (its sign-in cookie) must be the one coming back.
        if (string.IsNullOrEmpty(browserBinding) || !SecureTokens.HashEquals(browserBinding, state[Keys.Binding]))
        {
            throw new OAuthException(OAuthErrors.AccessDenied, "This connection was not started in this browser. Start again from your application.", 403);
        }

        // The store sign-in goes on whatever happens here: without a connection the gateway says where to connect.
        var next = new Uri(state[Keys.Next]);
        if (callback.Error is { Length: > 0 } error || string.IsNullOrEmpty(callback.Code) || Expired(state))
        {
            LogNotConnected(logger, state[Keys.Server], callback.Error ?? "expired or no code");
            return next;
        }

        var server = await ServerAsync(Guid.Parse(state[Keys.Server]), cancellationToken);
        try
        {
            await RedeemAsync(server, Guid.Parse(state[Keys.User]), callback.Code, state[Keys.Verifier], cancellationToken);
        }
        catch (Exception ex) when (ex is UpstreamException or ConflictException)
        {
            LogNotConnected(logger, server.Slug, ex.Message);
        }

        return next;
    }

    public async Task<AuthorizeUrlDto> StartAsync(string slug, ConnectAccountRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var userId = currentUser.RequireUserId();
        var server = await db.FindServerAsync(slug, cancellationToken);
        (await db.AccessAsync(await db.ViewerAsync(currentUser, cancellationToken), server, cancellationToken)).Ensure(AccessLevel.Viewer, "Server not found");
        if (server.Connection is not { Method: UserTokenMethod.Authorization } settings)
        {
            throw new ConflictException("This server does not ask its users to connect their account");
        }

        var verifier = Pkce.NewVerifier();
        var state = Seal(new Dictionary<string, string>
        {
            [Keys.Kind] = WebKind,
            [Keys.Server] = server.Id.ToString(),
            [Keys.User] = userId.ToString(),
            [Keys.Verifier] = verifier,
            [Keys.Next] = SafePath(request.ReturnPath) ?? $"/servers/{server.Slug}",
        });
        return new AuthorizeUrlDto(AuthorizeUrl(server, settings, state, verifier).AbsoluteUri);
    }

    public async Task<ConnectAccountResult> CompleteAsync(ConnectAccountCallbackRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var userId = currentUser.RequireUserId();
        var state = Open(request.State, WebKind) ?? throw Invalid("state", "Invalid or tampered connection state: connect again");
        if (state[Keys.User] != userId.ToString())
        {
            throw new ForbiddenException("This connection was started by another user");
        }

        if (Expired(state))
        {
            throw Invalid("state", "The connection took too long: connect again");
        }

        if (string.IsNullOrWhiteSpace(request.Code))
        {
            throw Invalid("code", "The authorization server returned no code");
        }

        var server = await ServerAsync(Guid.Parse(state[Keys.Server]), cancellationToken);
        await RedeemAsync(server, userId, request.Code, state[Keys.Verifier], cancellationToken);
        return new ConnectAccountResult(state[Keys.Next]);
    }

    private async Task RedeemAsync(ServerEntity server, Guid userId, string code, string verifier, CancellationToken ct)
    {
        if (server.Connection is not { Method: UserTokenMethod.Authorization, TokenEndpoint: { } tokenEndpoint } settings)
        {
            throw new ConflictException("This server does not ask its users to connect their account anymore");
        }

        var form = new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["redirect_uri"] = CallbackUrl(Store),
            ["code_verifier"] = verifier,
        };
        if (UserTokens.Resource(server, settings) is { } resource)
        {
            form["resource"] = resource;
        }

        OAuthTokens tokens;
        try
        {
            tokens = await connector.RequestTokenAsync(new Uri(tokenEndpoint), form, settings.ClientId, UserTokens.ClientSecret(secrets, server), ct);
        }
        catch (UpstreamException ex)
        {
            throw new ConflictException($"The server's authorization server refused the connection: {ex.Message}");
        }

        await UserTokens.SaveAsync(db, secrets, clock, server.Id, userId, tokens, previousRefreshToken: null, ct);
        await gateway.EvictAsync(server.Slug);
        LogConnected(logger, server.Slug, userId);
    }

    private async Task<bool> HasUsableCredentialAsync(Guid serverId, Guid userId, CancellationToken ct)
    {
        var credential = await db.ServerCredentials.AsNoTracking().FirstOrDefaultAsync(c => c.ServerId == serverId && c.UserId == userId, ct);
        return credential is not null
            && (credential.ExpiresAt is null || credential.ExpiresAt > clock.GetUtcNow().AddSeconds(60)
                || secrets.Unprotect(credential.SecretsProtected).ContainsKey(UserTokens.RefreshToken));
    }

    private Uri AuthorizeUrl(ServerEntity server, RemoteConnectionSettings settings, string state, string verifier)
    {
        var endpoint = settings.AuthorizationEndpoint ?? throw new ConflictException("The connection has no authorization endpoint");
        var query = new Dictionary<string, string?>
        {
            ["response_type"] = "code",
            ["client_id"] = settings.ClientId,
            ["redirect_uri"] = CallbackUrl(Store),
            ["scope"] = settings.Scopes,
            ["state"] = state,
            ["code_challenge"] = Pkce.Challenge(verifier),
            ["code_challenge_method"] = Pkce.Method,
            ["resource"] = UserTokens.Resource(server, settings),
        };
        return AuthorizationResponse.Build(endpoint, query);
    }

    private string Seal(Dictionary<string, string> data)
    {
        data[Keys.Expires] = clock.GetUtcNow().Add(Lifetime).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        return secrets.Protect(data);
    }

    private IReadOnlyDictionary<string, string>? Open(string? value, params string[] kinds)
    {
        if (string.IsNullOrEmpty(value))
        {
            return null;
        }

        try
        {
            var data = secrets.Unprotect(value);
            return kinds.Contains(data.GetValueOrDefault(Keys.Kind)) && data.ContainsKey(Keys.Server) && data.ContainsKey(Keys.User) ? data : null;
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    private bool Expired(IReadOnlyDictionary<string, string> state) =>
        !long.TryParse(state.GetValueOrDefault(Keys.Expires), NumberStyles.Integer, CultureInfo.InvariantCulture, out var expires)
        || DateTimeOffset.FromUnixTimeSeconds(expires) < clock.GetUtcNow();

    private async Task<ServerEntity> ServerAsync(Guid id, CancellationToken ct) =>
        await db.Servers.Include(s => s.Versions).FirstOrDefaultAsync(s => s.Id == id, ct) ?? throw new NotFoundException("Server not found");

    /// <summary>A path of the web app (never another site).</summary>
    private static string? SafePath(string? path) =>
        path is { Length: > 1 and <= 512 } && path[0] == '/' && path[1] != '/' && path[1] != '\\' && !path.Contains("://", StringComparison.Ordinal) ? path : null;

    private static ValidationException Invalid(string field, string message) => new(message, new Dictionary<string, string[]> { [field] = [message] });

    private static class Keys
    {
        public const string Kind = "kind";
        public const string Server = "server";
        public const string User = "user";
        public const string Verifier = "verifier";
        public const string Binding = "binding";
        public const string Next = "next";
        public const string Expires = "expires";
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Store sign-in chained to the authorization of server {Slug} for user {UserId}")]
    private static partial void LogChained(ILogger logger, string slug, Guid userId);

    [LoggerMessage(Level = LogLevel.Information, Message = "User {UserId} connected their account to server {Slug}")]
    private static partial void LogConnected(ILogger logger, string slug, Guid userId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Chained authorization of server {Server} did not connect the user: {Reason}")]
    private static partial void LogNotConnected(ILogger logger, string server, string reason);
}

/// <summary>Per-user tokens of the per-user authorization: storage (encrypted), refresh, account shown to the user.</summary>
internal static class UserTokens
{
    public const string AccessToken = "access_token";
    public const string RefreshToken = "refresh_token";
    public const string Account = "account";

    private static readonly ConcurrentDictionary<(Guid Server, Guid User), SemaphoreSlim> Locks = new();

    /// <summary>One refresh at a time per user and server (refresh tokens rotate).</summary>
    public static SemaphoreSlim Lock(Guid serverId, Guid userId) => Locks.GetOrAdd((serverId, userId), _ => new SemaphoreSlim(1, 1));

    /// <summary>RFC 8707 resource: the configured one or the server URL; never sent to Entra ID (AADSTS9010010).</summary>
    public static string? Resource(ServerEntity server, RemoteConnectionSettings settings) =>
        ConnectionResource.IsEntra(settings.TokenEndpoint) || ConnectionResource.IsEntra(settings.AuthorizationEndpoint)
            ? null
            : settings.Resource ?? server.LatestVersion?.RemoteUrl;

    public static string? ClientSecret(ISecretProtector secrets, ServerEntity server) =>
        secrets.Unprotect(server.ConnectionSecretsProtected).GetValueOrDefault("client_secret");

    public static async Task SaveAsync(IStoreDbContext db, ISecretProtector secrets, TimeProvider clock, Guid serverId, Guid userId, OAuthTokens tokens, string? previousRefreshToken, CancellationToken ct)
    {
        var values = new Dictionary<string, string> { [AccessToken] = tokens.AccessToken };
        if ((tokens.RefreshToken ?? previousRefreshToken) is { Length: > 0 } refresh)
        {
            values[RefreshToken] = refresh;
        }

        if (AccountOf(tokens.AccessToken) is { } account)
        {
            values[Account] = account;
        }

        var now = clock.GetUtcNow();
        var credential = await db.ServerCredentials.FirstOrDefaultAsync(c => c.ServerId == serverId && c.UserId == userId, ct);
        if (credential is null)
        {
            db.ServerCredentials.Add(new ServerCredentialEntity
            {
                ServerId = serverId,
                UserId = userId,
                SecretsProtected = secrets.Protect(values),
                ExpiresAt = tokens.ExpiresAt,
                CreatedAt = now,
                UpdatedAt = now,
            });
        }
        else
        {
            if (!values.ContainsKey(Account) && secrets.Unprotect(credential.SecretsProtected).GetValueOrDefault(Account) is { } known)
            {
                values[Account] = known;
            }

            credential.SecretsProtected = secrets.Protect(values);
            credential.ExpiresAt = tokens.ExpiresAt;
            credential.UpdatedAt = now;
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>Who the token is for, read (not validated: display only) from a JWT access token.</summary>
    public static string? AccountOf(string accessToken)
    {
        var parts = accessToken.Split('.');
        if (parts.Length != 3)
        {
            return null;
        }

        try
        {
            var payload = parts[1].Replace('-', '+').Replace('_', '/');
            payload = payload.PadRight(payload.Length + ((4 - (payload.Length % 4)) % 4), '=');
            using var json = JsonDocument.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(payload)));
            foreach (var claim in (string[])["preferred_username", "upn", "email", "unique_name", "name", "login", "sub"])
            {
                if (json.RootElement.TryGetProperty(claim, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 and <= 256 } text)
                {
                    return text;
                }
            }
        }
        catch (Exception ex) when (ex is FormatException or JsonException or ArgumentException)
        {
            // not a JWT
        }

        return null;
    }
}
