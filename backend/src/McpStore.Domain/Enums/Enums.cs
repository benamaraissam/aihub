using System.Text.Json.Serialization;

namespace McpStore.Domain.Enums;

/// <summary>Lifecycle of a publication (server or skill).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<PublicationStatus>))]
public enum PublicationStatus
{
    [JsonStringEnumMemberName("draft")] Draft,
    [JsonStringEnumMemberName("pending")] Pending,
    [JsonStringEnumMemberName("approved")] Approved,
    [JsonStringEnumMemberName("rejected")] Rejected,
    [JsonStringEnumMemberName("archived")] Archived,
}

/// <summary>How clients authenticate against a published MCP server.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<AuthType>))]
public enum AuthType
{
    [JsonStringEnumMemberName("none")] None,
    [JsonStringEnumMemberName("oauth2")] OAuth2,
    [JsonStringEnumMemberName("api_key")] ApiKey,
}

/// <summary>MCP transport of a server version.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<TransportType>))]
public enum TransportType
{
    [JsonStringEnumMemberName("stdio")] Stdio,
    [JsonStringEnumMemberName("streamable-http")] StreamableHttp,
    [JsonStringEnumMemberName("sse")] Sse,
}

/// <summary>Distribution channel of a server version.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<PackageRegistry>))]
public enum PackageRegistry
{
    [JsonStringEnumMemberName("npm")] Npm,
    [JsonStringEnumMemberName("pypi")] Pypi,
    [JsonStringEnumMemberName("oci")] Oci,
    [JsonStringEnumMemberName("nuget")] Nuget,
    [JsonStringEnumMemberName("remote")] Remote,
    [JsonStringEnumMemberName("binary")] Binary,
}

/// <summary>What an install record points at.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<InstallTarget>))]
public enum InstallTarget
{
    [JsonStringEnumMemberName("server")] Server,
    [JsonStringEnumMemberName("skill")] Skill,
}

/// <summary>Who can see a server or skill: everyone (after moderation) or only its owner, the people and teams it is shared with, and admins.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<Visibility>))]
public enum Visibility
{
    [JsonStringEnumMemberName("public")] Public,
    [JsonStringEnumMemberName("private")] Private,
}

/// <summary>Permission granted by a share: read-only, or management (edit, publish versions, share).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ShareRole>))]
public enum ShareRole
{
    [JsonStringEnumMemberName("viewer")] Viewer,
    [JsonStringEnumMemberName("manager")] Manager,
}

/// <summary>Effective permission of the caller on a server or skill, lowest to highest.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<AccessLevel>))]
public enum AccessLevel
{
    [JsonStringEnumMemberName("none")] None,
    [JsonStringEnumMemberName("viewer")] Viewer,
    [JsonStringEnumMemberName("manager")] Manager,
    [JsonStringEnumMemberName("owner")] Owner,
    [JsonStringEnumMemberName("admin")] Admin,
}

/// <summary>How the store authenticates to a remote (Streamable HTTP / SSE) MCP server it proxies or tests.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ConnectionMode>))]
public enum ConnectionMode
{
    /// <summary>No credentials (or only the admin gateway headers).</summary>
    [JsonStringEnumMemberName("none")] None,

    /// <summary>A key sent in a header: one shared key, or each user's own key.</summary>
    [JsonStringEnumMemberName("api_key")] ApiKey,

    /// <summary>OAuth 2.0 client credentials: one service identity for every user.</summary>
    [JsonStringEnumMemberName("oauth_client_credentials")] OAuthClientCredentials,

    /// <summary>
    /// Microsoft Entra ID On-Behalf-Of: the gateway exchanges the user's own sign-in at the store for a token of the
    /// server's API, so the server sees each user. Nothing is stored per user or per server.
    /// </summary>
    [JsonStringEnumMemberName("oauth_on_behalf_of")] OAuthOnBehalfOf,

    /// <summary>
    /// Act as each user: the store gets a token of the server for every user by the <see cref="UserTokenMethod"/> that fits
    /// the server's authorization server (On-Behalf-Of, token exchange, or a one-time authorization per user).
    /// </summary>
    [JsonStringEnumMemberName("oauth_user")] OAuthUser,
}

/// <summary>How the store gets each user's token in <see cref="ConnectionMode.OAuthUser"/>.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<UserTokenMethod>))]
public enum UserTokenMethod
{
    /// <summary>Microsoft Entra ID On-Behalf-Of with the store's own application: no step for the user.</summary>
    [JsonStringEnumMemberName("on_behalf_of")] OnBehalfOf,

    /// <summary>RFC 8693 token exchange of the user's store sign-in at an authorization server that trusts it: no step for the user.</summary>
    [JsonStringEnumMemberName("token_exchange")] TokenExchange,

    /// <summary>Authorization code + PKCE at the server's authorization server, once per user (tokens stored encrypted, refreshed).</summary>
    [JsonStringEnumMemberName("authorization")] Authorization,
}

/// <summary>How a user is connected to Azure DevOps.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<DevOpsCredentialKind>))]
public enum DevOpsCredentialKind
{
    /// <summary>Microsoft Entra OAuth (delegated <c>user_impersonation</c> on Azure DevOps).</summary>
    [JsonStringEnumMemberName("oauth")] OAuth,

    /// <summary>Personal access token for one organization (fallback).</summary>
    [JsonStringEnumMemberName("pat")] Pat,
}

/// <summary>How an OAuth client application became known to the store's authorization server.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<OAuthClientKind>))]
public enum OAuthClientKind
{
    /// <summary>Registered by the client itself (RFC 7591 dynamic client registration).</summary>
    [JsonStringEnumMemberName("dynamic")] Dynamic,

    /// <summary>The client id is an HTTPS URL serving the client's metadata (OAuth Client ID Metadata Document).</summary>
    [JsonStringEnumMemberName("metadata_document")] MetadataDocument,

    /// <summary>Created by an administrator (optionally confidential, with a secret).</summary>
    [JsonStringEnumMemberName("manual")] Manual,
}

/// <summary>Whether an OAuth client may sign users in.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<OAuthClientStatus>))]
public enum OAuthClientStatus
{
    [JsonStringEnumMemberName("active")] Active,

    /// <summary>Waiting for an administrator (redirect URI on an untrusted host, or approval required by policy).</summary>
    [JsonStringEnumMemberName("pending")] Pending,

    /// <summary>Refused: no sign-in, refresh tokens and access tokens stop working immediately.</summary>
    [JsonStringEnumMemberName("blocked")] Blocked,
}
