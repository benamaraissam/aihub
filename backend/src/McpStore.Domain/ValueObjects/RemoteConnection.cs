using System.Text.Json.Serialization;
using McpStore.Domain.Enums;

namespace McpStore.Domain.ValueObjects;

/// <summary>Non-secret connection settings of a remote MCP server (secrets are stored encrypted beside them).</summary>
public sealed record RemoteConnectionSettings
{
    public ConnectionMode Mode { get; init; } = ConnectionMode.None;

    /// <summary>API key header, e.g. <c>Authorization</c> or <c>X-API-Key</c>.</summary>
    public string HeaderName { get; init; } = "Authorization";

    /// <summary>Text before the key, e.g. <c>Bearer </c> (empty for raw keys).</summary>
    public string HeaderPrefix { get; init; } = "Bearer ";

    /// <summary>API key mode: each user enters their own key instead of one shared key.</summary>
    public bool PerUser { get; init; }

    public string? AuthorizationEndpoint { get; init; }

    public string? TokenEndpoint { get; init; }

    public string? RegistrationEndpoint { get; init; }

    public string? ClientId { get; init; }

    /// <summary>Space separated scopes (On-Behalf-Of: the server's API scope, e.g. <c>api://&lt;app-id&gt;/.default</c>).</summary>
    public string? Scopes { get; init; }

    /// <summary>RFC 8707 resource indicator sent with the client credentials grant.</summary>
    public string? Resource { get; init; }

    /// <summary>Each user needs their own credential.</summary>
    [JsonIgnore]
    public bool RequiresUserCredential => Mode == ConnectionMode.ApiKey && PerUser;

    /// <summary>The gateway keeps one upstream session per user: personal keys, or each user's own On-Behalf-Of token.</summary>
    [JsonIgnore]
    public bool PerUserSession => RequiresUserCredential || Mode == ConnectionMode.OAuthOnBehalfOf;
}
