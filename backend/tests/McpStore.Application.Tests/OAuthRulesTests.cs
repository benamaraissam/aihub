using McpStore.Application.OAuth;

namespace McpStore.Application.Tests;

public sealed class RedirectUriPolicyTests
{
    private static readonly string[] Trusted = ["vscode.dev", "*.contoso.example"];

    [Theory]
    [InlineData("http://127.0.0.1:33418/callback", RedirectUriTrust.Loopback)]
    [InlineData("http://localhost/cb", RedirectUriTrust.Loopback)]
    [InlineData("http://[::1]:8080/", RedirectUriTrust.Loopback)]
    [InlineData("vscode://vscode.github-authentication/did-authenticate", RedirectUriTrust.Native)]
    [InlineData("cursor://anysphere.cursor-retrieval/oauth", RedirectUriTrust.Native)]
    [InlineData("https://vscode.dev/redirect", RedirectUriTrust.TrustedHttps)]
    [InlineData("https://agents.contoso.example/cb", RedirectUriTrust.TrustedHttps)]
    [InlineData("https://contoso.example.evil.com/cb", RedirectUriTrust.UntrustedHttps)]
    [InlineData("https://partner.example/cb", RedirectUriTrust.UntrustedHttps)]
    [InlineData("http://partner.example/cb", RedirectUriTrust.Invalid)]
    [InlineData("https://partner.example/cb#fragment", RedirectUriTrust.Invalid)]
    [InlineData("https://user:pass@partner.example/cb", RedirectUriTrust.Invalid)]
    [InlineData("javascript:alert(1)", RedirectUriTrust.Invalid)]
    [InlineData("data:text/html,hi", RedirectUriTrust.Invalid)]
    [InlineData("file:///etc/passwd", RedirectUriTrust.Invalid)]
    [InlineData("/relative/callback", RedirectUriTrust.Invalid)]
    [InlineData("", RedirectUriTrust.Invalid)]
    public void Classifies_redirect_uris(string uri, RedirectUriTrust expected) =>
        RedirectUriPolicy.Classify(uri, Trusted).Should().Be(expected);

    [Fact]
    public void Loopback_matches_any_port_but_nothing_else_is_loose()
    {
        string[] registered = ["http://127.0.0.1/callback", "https://vscode.dev/redirect"];
        RedirectUriPolicy.Matches(registered, "http://127.0.0.1:51234/callback").Should().BeTrue();
        RedirectUriPolicy.Matches(registered, "http://127.0.0.1:51234/other").Should().BeFalse();
        RedirectUriPolicy.Matches(registered, "http://localhost:51234/callback").Should().BeFalse("hosts are not interchangeable");
        RedirectUriPolicy.Matches(registered, "https://vscode.dev/redirect").Should().BeTrue();
        RedirectUriPolicy.Matches(registered, "https://vscode.dev/redirect/").Should().BeFalse();
        RedirectUriPolicy.Matches(registered, "https://vscode.dev:8443/redirect").Should().BeFalse();
    }

    [Fact]
    public void Only_trusted_redirects_are_auto_approved()
    {
        RedirectUriPolicy.AllAutoApproved(["http://127.0.0.1/cb", "vscode://x/y", "https://vscode.dev/redirect"], Trusted).Should().BeTrue();
        RedirectUriPolicy.AllAutoApproved(["http://127.0.0.1/cb", "https://partner.example/cb"], Trusted).Should().BeFalse();
    }
}

public sealed class OAuthPrimitivesTests
{
    [Fact]
    public void Pkce_verifies_s256_challenges()
    {
        // RFC 7636 appendix B
        const string verifier = "dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk";
        Pkce.Challenge(verifier).Should().Be("E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM");
        Pkce.Verify(verifier, "E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM").Should().BeTrue();
        Pkce.Verify("x".PadRight(43, 'x'), "E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM").Should().BeFalse();
        Pkce.Verify("too-short", Pkce.Challenge("too-short")).Should().BeFalse("verifiers are 43 to 128 characters");
        Pkce.IsValidChallenge("E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM").Should().BeTrue();
        Pkce.IsValidChallenge("plain-text-challenge").Should().BeFalse();
    }

    [Theory]
    [InlineData(null, "https://store.example/mcp")]
    [InlineData("https://store.example/mcp/", "https://store.example/mcp")]
    [InlineData("https://store.example/mcp/saved", "https://store.example/mcp/saved")]
    [InlineData("https://store.example/gateway/io-github-acme-time/mcp", "https://store.example/gateway/io-github-acme-time/mcp")]
    public void Resources_are_normalised(string? resource, string expected)
    {
        McpResources.TryNormalize("https://store.example", resource, out var normalized).Should().BeTrue();
        normalized.Should().Be(expected);
    }

    [Theory]
    [InlineData("https://evil.example/mcp")]
    [InlineData("https://store.example.evil.com/mcp")]
    [InlineData("https://store.example/api/admin")]
    [InlineData("https://store.example/gateway/../api/mcp")]
    [InlineData("https://store.example/mcp?x=1")]
    [InlineData("https://store.example/mcp/other")]
    public void Foreign_resources_are_refused(string resource) =>
        McpResources.TryNormalize("https://store.example", resource, out _).Should().BeFalse();

    [Fact]
    public void Request_paths_map_to_resources()
    {
        McpResources.ForPath("https://store.example", "/mcp").Should().Be("https://store.example/mcp");
        McpResources.ForPath("https://store.example", "/gateway/time/mcp").Should().Be("https://store.example/gateway/time/mcp");
        McpResources.ForPath("https://store.example", "/api/auth/me").Should().BeNull();
    }

    [Theory]
    [InlineData(null, "mcp")]
    [InlineData("openid profile email", "mcp")]
    [InlineData("mcp offline_access", "mcp offline_access")]
    [InlineData("offline_access", "mcp offline_access")]
    public void Unknown_scopes_are_dropped_and_mcp_is_always_granted(string? requested, string granted) =>
        OAuthScopes.Grant(requested).Should().Be(granted);

    [Fact]
    public void Secure_tokens_are_random_and_hashed()
    {
        var a = SecureTokens.Create("p_");
        a.Should().StartWith("p_").And.HaveLength(45).And.NotBe(SecureTokens.Create("p_"));
        SecureTokens.HashEquals(a, SecureTokens.Hash(a)).Should().BeTrue();
        SecureTokens.HashEquals(a + "x", SecureTokens.Hash(a)).Should().BeFalse();
    }
}
