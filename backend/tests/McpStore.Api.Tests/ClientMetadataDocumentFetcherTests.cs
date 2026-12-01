using System.Net;
using McpStore.Infrastructure.OAuth;

namespace McpStore.Api.Tests;

public sealed class ClientMetadataDocumentFetcherTests
{
    [Theory]
    [InlineData("vscode.dev", "vscode.dev", false)]
    [InlineData("vscode.dev", "VSCODE.dev", false)]
    [InlineData("vscode.dev", "proxy.corp.local", true)]
    [InlineData(null, "vscode.dev", false)]
    public void A_socket_to_another_host_is_the_configured_proxy(string? requested, string connected, bool proxy) =>
        ClientMetadataDocumentFetcher.IsProxyHop(requested, connected).Should().Be(proxy);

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
