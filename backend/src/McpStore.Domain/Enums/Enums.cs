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
