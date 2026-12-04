using McpStore.Application.Validation;

namespace McpStore.Application.Tests;

public sealed class RemoteUrlRulesTests
{
    [Theory]
    [InlineData("https://mcp.example.com/mcp", true)]
    [InlineData("http://127.0.0.1:5090/mcp", true)]
    [InlineData("http://localhost:5090/mcp", true)]
    [InlineData("http://[::1]:5090/mcp", true)]
    [InlineData(null, true)]
    [InlineData("http://mcp.example.com/mcp", false)]
    [InlineData("http://127.0.0.1.evil.example/mcp", false)]
    [InlineData("http://localhost.evil.example/mcp", false)]
    [InlineData("ftp://127.0.0.1/mcp", false)]
    [InlineData("not a url", false)]
    public void Remote_urls_use_https_except_on_this_machine(string? url, bool allowed) =>
        Urls.IsSecureRemote(url).Should().Be(allowed);
}
