using System.Text.Json.Nodes;
using McpStore.Application.Abstractions;
using McpStore.Application.Options;
using McpStore.Domain.Entities;
using McpStore.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace McpStore.Application.OAuth;

/// <summary>How the authorization server learns about client applications.</summary>
public interface IOAuthClientRegistry
{
    /// <summary>RFC 7591 dynamic registration of a public client.</summary>
    Task<ClientRegistrationResponse> RegisterAsync(ClientRegistrationRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// The client with this id (tracked), or <c>null</c>. An HTTPS client id is resolved through its metadata document,
    /// fetched on first use and refreshed after <see cref="OAuthServerOptions.MetadataCacheHours"/>.
    /// </summary>
    Task<OAuthClientEntity?> FindAsync(string? clientId, CancellationToken cancellationToken = default);

    /// <summary>Authenticates a client at the token / revocation endpoint (secret for confidential clients, id only for public ones).</summary>
    /// <exception cref="OAuthException"><c>invalid_client</c>.</exception>
    Task<OAuthClientEntity> AuthenticateAsync(ClientCredentials credentials, CancellationToken cancellationToken = default);
}

internal sealed partial class OAuthClientRegistry(
    IStoreDbContext db,
    IClientMetadataDocumentFetcher metadataFetcher,
    IOptions<OAuthServerOptions> options,
    TimeProvider clock,
    ILogger<OAuthClientRegistry> logger) : IOAuthClientRegistry
{
    public const string ClientIdPrefix = "mcpc_";

    private const string DefaultClientName = "MCP client";

    private static readonly string[] AllowedGrantTypes = ["authorization_code", "refresh_token"];

    private OAuthServerOptions Options => options.Value;

    public async Task<ClientRegistrationResponse> RegisterAsync(ClientRegistrationRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!Options.DynamicClientRegistration)
        {
            throw new OAuthException(OAuthErrors.AccessDenied, "Dynamic client registration is disabled on this store; ask an administrator for a client id", 403);
        }

        var metadata = ClientMetadata.FromRegistration(request);
        var trusted = Options.ResolveTrustedRedirectHosts();
        var client = new OAuthClientEntity
        {
            ClientId = SecureTokens.Create(ClientIdPrefix)[..(ClientIdPrefix.Length + 22)],
            Name = metadata.Name,
            Kind = OAuthClientKind.Dynamic,
            Status = InitialStatus(metadata.RedirectUris, trusted),
            RedirectUris = metadata.RedirectUris.ToList(),
            ClientUri = metadata.ClientUri,
            LogoUri = metadata.LogoUri,
            SoftwareId = metadata.SoftwareId,
            SoftwareVersion = metadata.SoftwareVersion,
            CreatedAt = clock.GetUtcNow(),
        };
        db.OAuthClients.Add(client);
        await db.SaveChangesAsync(cancellationToken);
        LogRegistered(logger, client.ClientId, client.Name, client.Status);

        return new ClientRegistrationResponse
        {
            ClientId = client.ClientId,
            ClientIdIssuedAt = client.CreatedAt.ToUnixTimeSeconds(),
            ClientName = client.Name,
            RedirectUris = client.RedirectUris,
            Scope = string.Join(' ', OAuthScopes.Supported),
            Status = client.Status,
        };
    }

    public async Task<OAuthClientEntity?> FindAsync(string? clientId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(clientId) || clientId.Length > OAuthClientEntity.MaxClientIdLength)
        {
            return null;
        }

        var client = await db.OAuthClients.FirstOrDefaultAsync(c => c.ClientId == clientId, cancellationToken);
        if (!IsMetadataDocumentUrl(clientId, out var url))
        {
            return client;
        }

        if (!Options.ClientIdMetadataDocuments)
        {
            return null;
        }

        var fresh = client?.MetadataRefreshedAt is { } refreshed && refreshed.AddHours(Options.MetadataCacheHours) > clock.GetUtcNow();
        if (fresh || client?.Status == OAuthClientStatus.Blocked)
        {
            return client;
        }

        ClientMetadata metadata;
        try
        {
            metadata = ClientMetadata.FromDocument(await metadataFetcher.FetchAsync(url, cancellationToken), clientId);
        }
        catch (OAuthException ex) when (client is not null)
        {
            // Keep serving the last good copy when the client's site is briefly unavailable.
            LogMetadataRefreshFailed(logger, clientId, ex.Message);
            return client;
        }

        var trusted = Options.ResolveTrustedRedirectHosts().Append(url.Host.ToLowerInvariant()).ToList();
        if (client is null)
        {
            client = new OAuthClientEntity
            {
                ClientId = clientId,
                Name = metadata.Name == DefaultClientName ? url.Host : metadata.Name,
                Kind = OAuthClientKind.MetadataDocument,
                Status = InitialStatus(metadata.RedirectUris, trusted),
                CreatedAt = clock.GetUtcNow(),
            };
            db.OAuthClients.Add(client);
            LogRegistered(logger, client.ClientId, client.Name, client.Status);
        }
        else if (client.Status == OAuthClientStatus.Active && !RedirectUriPolicy.AllAutoApproved(metadata.RedirectUris, trusted)
                 && metadata.RedirectUris.Except(client.RedirectUris, StringComparer.Ordinal).Any())
        {
            // A new, untrusted redirect URI appeared in the document: back to the administrator.
            client.Status = OAuthClientStatus.Pending;
        }

        client.RedirectUris = metadata.RedirectUris.ToList();
        client.ClientUri = metadata.ClientUri;
        client.LogoUri = metadata.LogoUri;
        client.SoftwareId = metadata.SoftwareId;
        client.SoftwareVersion = metadata.SoftwareVersion;
        client.MetadataRefreshedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);
        return client;
    }

    public async Task<OAuthClientEntity> AuthenticateAsync(ClientCredentials credentials, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(credentials);
        var client = await FindAsync(credentials.ClientId, cancellationToken)
            ?? throw OAuthException.InvalidClient("Unknown client");
        if (client.IsConfidential)
        {
            if (string.IsNullOrEmpty(credentials.ClientSecret) || !SecureTokens.HashEquals(credentials.ClientSecret, client.SecretHash!))
            {
                throw OAuthException.InvalidClient("Client authentication failed");
            }
        }
        else if (!string.IsNullOrEmpty(credentials.ClientSecret))
        {
            throw OAuthException.InvalidClient("This client is public: it has no secret");
        }

        if (client.Status != OAuthClientStatus.Active)
        {
            throw new OAuthException(OAuthErrors.UnauthorizedClient, client.Status == OAuthClientStatus.Blocked
                ? "This application has been blocked by an administrator"
                : "This application is waiting for an administrator's approval");
        }

        return client;
    }

    /// <summary>Client id metadata documents: an HTTPS URL with a path, no fragment / credentials / dot segments.</summary>
    public static bool IsMetadataDocumentUrl(string clientId, out Uri url)
    {
        url = null!;
        if (!clientId.StartsWith("https://", StringComparison.Ordinal)
            || !Uri.TryCreate(clientId, UriKind.Absolute, out var parsed)
            || parsed.AbsolutePath.Length <= 1
            || !string.IsNullOrEmpty(parsed.Fragment)
            || !string.IsNullOrEmpty(parsed.UserInfo)
            || clientId.Contains("/./", StringComparison.Ordinal)
            || clientId.Contains("/../", StringComparison.Ordinal))
        {
            return false;
        }

        url = parsed;
        return true;
    }

    private OAuthClientStatus InitialStatus(IEnumerable<string> redirectUris, IReadOnlyCollection<string> trustedHosts) =>
        !Options.RequireApproval && RedirectUriPolicy.AllAutoApproved(redirectUris, trustedHosts)
            ? OAuthClientStatus.Active
            : OAuthClientStatus.Pending;

    [LoggerMessage(Level = LogLevel.Information, Message = "OAuth client {ClientId} ({Name}) registered as {Status}")]
    private static partial void LogRegistered(ILogger logger, string clientId, string name, OAuthClientStatus status);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Client metadata document {ClientId} could not be refreshed: {Reason}")]
    private static partial void LogMetadataRefreshFailed(ILogger logger, string clientId, string reason);

    /// <summary>Validated client metadata, from a registration request or a metadata document.</summary>
    private sealed record ClientMetadata(
        string Name,
        IReadOnlyList<string> RedirectUris,
        string? ClientUri,
        string? LogoUri,
        string? SoftwareId,
        string? SoftwareVersion)
    {
        public static ClientMetadata FromRegistration(ClientRegistrationRequest request)
        {
            if (request.TokenEndpointAuthMethod is not (null or "none"))
            {
                throw Metadata("Only public clients (token_endpoint_auth_method \"none\") can register; ask an administrator for a confidential client");
            }

            if (request.GrantTypes is { } grants && grants.Except(AllowedGrantTypes, StringComparer.Ordinal).Any())
            {
                throw Metadata("Supported grant_types are authorization_code and refresh_token");
            }

            if (request.ResponseTypes is { } responses && responses.Any(r => r != "code"))
            {
                throw Metadata("The only supported response_type is code");
            }

            return Create(request.ClientName, request.RedirectUris, request.ClientUri, request.LogoUri, request.SoftwareId, request.SoftwareVersion);
        }

        public static ClientMetadata FromDocument(JsonObject document, string clientId)
        {
            static string? Text(JsonObject o, string key) => o[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

            if (Text(document, "client_id") != clientId)
            {
                throw OAuthException.InvalidClient("The client metadata document's client_id does not match its URL");
            }

            if (Text(document, "token_endpoint_auth_method") is not (null or "none"))
            {
                throw OAuthException.InvalidClient("Only public metadata document clients (token_endpoint_auth_method \"none\") are supported");
            }

            var redirects = document["redirect_uris"] is JsonArray array
                ? array.Select(n => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : string.Empty).ToList()
                : null;
            try
            {
                return Create(Text(document, "client_name"), redirects, Text(document, "client_uri"), Text(document, "logo_uri"), Text(document, "software_id"), Text(document, "software_version"));
            }
            catch (OAuthException ex)
            {
                throw OAuthException.InvalidClient($"Invalid client metadata document: {ex.Message}");
            }
        }

        private static ClientMetadata Create(string? name, IReadOnlyList<string>? redirectUris, string? clientUri, string? logoUri, string? softwareId, string? softwareVersion)
        {
            if (redirectUris is not { Count: > 0 })
            {
                throw new OAuthException(OAuthErrors.InvalidRedirectUri, "redirect_uris is required");
            }

            if (redirectUris.Count > OAuthClientEntity.MaxRedirectUris)
            {
                throw new OAuthException(OAuthErrors.InvalidRedirectUri, $"At most {OAuthClientEntity.MaxRedirectUris} redirect URIs");
            }

            var invalid = redirectUris.FirstOrDefault(u => RedirectUriPolicy.Classify(u, []) == RedirectUriTrust.Invalid);
            if (invalid is not null)
            {
                throw new OAuthException(OAuthErrors.InvalidRedirectUri,
                    $"Redirect URI '{Truncate(invalid, 200)}' is not allowed: use https, http on a loopback address, or a private-use scheme, without fragment");
            }

            return new ClientMetadata(
                Truncate(string.IsNullOrWhiteSpace(name) ? DefaultClientName : name.Trim(), 100),
                redirectUris.Distinct(StringComparer.Ordinal).ToList(),
                HttpsOrNull(clientUri),
                HttpsOrNull(logoUri),
                TruncateOrNull(softwareId, 200),
                TruncateOrNull(softwareVersion, 100));
        }

        private static OAuthException Metadata(string description) => new(OAuthErrors.InvalidClientMetadata, description);

        private static string? HttpsOrNull(string? value) =>
            value is { Length: <= 1024 } && Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps ? value : null;

        private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];

        private static string? TruncateOrNull(string? value, int max) => string.IsNullOrWhiteSpace(value) ? null : Truncate(value.Trim(), max);
    }
}
