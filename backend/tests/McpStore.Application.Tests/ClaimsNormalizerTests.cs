using System.Security.Claims;
using McpStore.Application.Auth;
using McpStore.Application.Options;

namespace McpStore.Application.Tests;

public sealed class ClaimsNormalizerTests
{
    private static readonly AuthOptions Options = new() { Mode = AuthMode.Oidc, Authority = "https://idp" };

    [Fact]
    public void Entra_tokens_use_roles_scp_and_upn()
    {
        var principal = ClaimsNormalizer.Normalize(
        [
            new Claim("iss", "https://login.microsoftonline.com/tid/v2.0"), new Claim("sub", "abc"), new Claim("oid", "o"),
            new Claim("roles", "MCPStore.Admin"), new Claim("scp", "access_as_user"), new Claim("upn", "ada@contoso.com"),
            new Claim("name", "Ada"), new Claim("azp", "spa"),
        ], Options, "https://idp", TokenKinds.Jwt);

        principal.IsAdmin.Should().BeTrue();
        principal.Username.Should().Be("ada@contoso.com");
        principal.Email.Should().Be("ada@contoso.com");
        principal.Scopes.Should().Equal("access_as_user");
        principal.ClientId.Should().Be("spa");
        principal.Issuer.Should().Be("https://login.microsoftonline.com/tid/v2.0");
    }

    [Fact]
    public void Keycloak_realm_roles_are_detected()
    {
        var principal = ClaimsNormalizer.Normalize(
        [
            new Claim("sub", "kc"), new Claim("realm_access", "{\"roles\":[\"offline_access\",\"admin\"]}"),
            new Claim("preferred_username", "kc-user"), new Claim("scope", "openid profile"),
        ], Options, "https://kc/realms/main", TokenKinds.Jwt);

        principal.Roles.Should().Contain("admin");
        principal.IsAdmin.Should().BeTrue();
        principal.Scopes.Should().Equal("openid", "profile");
        principal.Issuer.Should().Be("https://kc/realms/main");
    }

    [Fact]
    public void Duende_singular_role_claims_and_json_arrays_are_supported()
    {
        var principal = ClaimsNormalizer.Normalize(
            [new Claim("sub", "d"), new Claim("role", "user"), new Claim("role", "mcp-store-admin")],
            Options, "https://duende", TokenKinds.Opaque);
        principal.Roles.Should().Equal("user", "mcp-store-admin");
        principal.IsAdmin.Should().BeTrue();
        principal.Username.Should().Be("d");
        principal.TokenKind.Should().Be("opaque");

        var json = ClaimsNormalizer.Normalize([new Claim("sub", "j"), new Claim("roles", "[\"publisher\"]")], Options, "x", TokenKinds.Jwt);
        json.Roles.Should().Equal("publisher");
        json.IsAdmin.Should().BeFalse();
    }

    [Fact]
    public void Missing_subject_is_rejected()
    {
        var act = () => ClaimsNormalizer.Normalize([new Claim("name", "x")], Options, "x", TokenKinds.Jwt);
        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Effective_settings_depend_on_the_mode()
    {
        var store = new StoreOptions { PublicUrl = "http://127.0.0.1:5080/" };
        new AuthOptions { Mode = AuthMode.Dev, Audience = "" }.EffectiveAudience.Should().Be("mcp-store-api");
        new AuthOptions { Mode = AuthMode.Dev }.EffectiveIssuer(store).Should().Be("http://127.0.0.1:5080/dev-idp");
        new AuthOptions { Mode = AuthMode.Oidc, Authority = "https://idp/", Audience = " " }.EffectiveAudience.Should().BeNull();
        new AuthOptions { Mode = AuthMode.Oidc, Authority = "https://idp/" }.EffectiveIssuer(store).Should().Be("https://idp");
    }
}
