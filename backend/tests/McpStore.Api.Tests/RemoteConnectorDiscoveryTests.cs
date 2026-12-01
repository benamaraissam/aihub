using McpStore.Infrastructure.Remote;

namespace McpStore.Api.Tests;

/// <summary>Reading the authorization server from a 401 challenge when the MCP server skips RFC 9728.</summary>
public sealed class RemoteConnectorDiscoveryTests
{
    [Fact]
    public void Reads_entra_style_and_rfc9728_challenge_parameters()
    {
        var parameters = RemoteConnector.ChallengeParameters([
            "Bearer realm=\"mcp.contoso.com\", authorization_uri=\"https://login.microsoftonline.com/tenant-1/oauth2/authorize\", resource_id=\"api://mcp-app\"",
            "Bearer resource_metadata=\"https://mcp.contoso.com/.well-known/oauth-protected-resource\", scope=\"files.read\"",
        ]);
        parameters["authorization_uri"].Should().Be("https://login.microsoftonline.com/tenant-1/oauth2/authorize");
        parameters["resource_id"].Should().Be("api://mcp-app");
        parameters["resource_metadata"].Should().Be("https://mcp.contoso.com/.well-known/oauth-protected-resource");
        parameters["scope"].Should().Be("files.read");
    }

    [Theory]
    [InlineData("https://login.microsoftonline.com/tenant-1/oauth2/authorize", "https://login.microsoftonline.com/tenant-1/v2.0")]
    [InlineData("https://login.microsoftonline.com/tenant-1/oauth2/v2.0/authorize", "https://login.microsoftonline.com/tenant-1/v2.0")]
    [InlineData("https://idp.example.com/realms/corp/protocol/openid-connect/auth", "https://idp.example.com/realms/corp/protocol/openid-connect")]
    [InlineData("https://auth.example.com/oauth2/authorize", "https://auth.example.com")]
    [InlineData("http://auth.example.com/authorize", null)]
    [InlineData(null, null)]
    public void Derives_the_issuer_from_the_authorization_uri(string? authorizationUri, string? expected) =>
        RemoteConnector.IssuerFromAuthorizationUri(authorizationUri).Should().Be(expected);
}
