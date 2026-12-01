using McpStore.Domain.Enums;

namespace McpStore.Domain.Entities;

/// <summary>
/// An application (VS Code, Claude, Cursor, a script…) allowed to obtain MCP access tokens from the store's OAuth
/// authorization server. Users never live here: they keep signing in through Entra ID / Duende / OIDC; this table
/// only describes the client apps, which the store manages itself (dynamic registration, client ID metadata documents
/// or manual creation by an administrator).
/// </summary>
public class OAuthClientEntity : EntityBase
{
    public const int MaxRedirectUris = 10;

    public const int MaxClientIdLength = 2048;

    /// <summary>
    /// Public identifier: <c>mcpc_…</c> for dynamic and manual clients, the metadata document URL for
    /// <see cref="OAuthClientKind.MetadataDocument"/> clients.
    /// </summary>
    public required string ClientId { get; set; }

    public required string Name { get; set; }

    public OAuthClientKind Kind { get; set; }

    public OAuthClientStatus Status { get; set; } = OAuthClientStatus.Active;

    /// <summary>Exact redirect URIs (loopback URIs match on any port, RFC 8252 §7.3).</summary>
    public List<string> RedirectUris { get; set; } = [];

    /// <summary>SHA-256 of the client secret (manual confidential clients only); <c>null</c> for public clients.</summary>
    public string? SecretHash { get; set; }

    public string? ClientUri { get; set; }

    public string? LogoUri { get; set; }

    public string? SoftwareId { get; set; }

    public string? SoftwareVersion { get; set; }

    /// <summary>Administrator who created a manual client.</summary>
    public Guid? CreatedById { get; set; }

    /// <summary>When a metadata document client was last fetched from its URL.</summary>
    public DateTimeOffset? MetadataRefreshedAt { get; set; }

    public DateTimeOffset? LastUsedAt { get; set; }

    public ICollection<OAuthGrantEntity> Grants { get; } = new List<OAuthGrantEntity>();

    public bool IsConfidential => SecretHash is not null;
}
