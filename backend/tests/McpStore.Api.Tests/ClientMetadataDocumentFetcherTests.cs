using System.Net;
using McpStore.Infrastructure.OAuth;

namespace McpStore.Api.Tests;

public sealed class ClientMetadataDocumentFetcherTests
{
    [Fact]
    public void A_proxy_tunnel_is_recognised_and_names_its_destination()
    {
        using var tunnel = new HttpRequestMessage(HttpMethod.Connect, "http://127.0.0.1:3128");
        tunnel.Headers.Host = "vscode.dev:443";
        ClientMetadataDocumentFetcher.ProxyTarget(tunnel, "127.0.0.1").Should().Be("vscode.dev", "a local proxy agent on 127.0.0.1 is trusted");

        using var direct = new HttpRequestMessage(HttpMethod.Get, "https://vscode.dev/oauth/client-metadata.json");
        ClientMetadataDocumentFetcher.ProxyTarget(direct, "vscode.dev").Should().BeNull("a direct socket keeps the public-address check");
        ClientMetadataDocumentFetcher.ProxyTarget(direct, "proxy.corp.local").Should().Be("vscode.dev");
    }

    [Theory]
    [InlineData("13.107.42.14", true)]
    [InlineData("10.1.2.3", false)]
    [InlineData("172.20.0.5", false)]
    [InlineData("192.168.1.10", false)]
    [InlineData("127.0.0.1", false)]
    [InlineData("169.254.169.254", false)]
    [InlineData("100.64.0.1", false)]
    [InlineData("::1", false)]
    [InlineData("fd00::1", false)]
    [InlineData("2606:4700::1111", true)]
    public void Only_public_addresses_are_reached_directly(string address, bool expected) =>
        ClientMetadataDocumentFetcher.IsPublic(IPAddress.Parse(address)).Should().Be(expected);
}
