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
    public void Entra_users_are_identified_by_their_object_id_not_the_per_application_sub()
    {
        Claim[] Token(string sub) =>
        [
            new Claim("iss", "https://login.microsoftonline.com/tid/v2.0"), new Claim("sub", sub),
            new Claim("oid", "89b57e17-0000-0000-0000-000000000001"), new Claim("tid", "tid"), new Claim("upn", "ada@contoso.com"),
        ];

        var website = ClaimsNormalizer.Normalize(Token("sub-for-the-website"), Options, "https://idp", TokenKinds.Session);
        var clientApp = ClaimsNormalizer.Normalize(Token("sub-for-a-client-app"), Options, "https://idp", TokenKinds.Jwt);

        website.Subject.Should().Be("89b57e17-0000-0000-0000-000000000001");
        clientApp.Subject.Should().Be(website.Subject, "one account whatever the application the user signed in with");
        website.LegacySubject.Should().Be("sub-for-the-website");
        clientApp.LegacySubject.Should().Be("sub-for-a-client-app");
    }

    [Fact]
    public void Entra_v1_and_v2_tokens_of_a_user_give_the_same_identity()
    {
        const string Provider = "https://login.microsoftonline.com/tid-1/v2.0";
        Claim[] Token(string issuer, string sub, string version) =>
        [
            new Claim("iss", issuer), new Claim("sub", sub), new Claim("oid", "oid-1"), new Claim("tid", "tid-1"),
            new Claim("ver", version), new Claim("upn", "ada@contoso.com"),
        ];

        var v2 = ClaimsNormalizer.Normalize(Token(Provider, "sub-a", "2.0"), Options, Provider, TokenKinds.Jwt);
        var v1 = ClaimsNormalizer.Normalize(Token("https://sts.windows.net/tid-1/", "sub-b", "1.0"), Options, Provider, TokenKinds.Jwt);

        v1.Issuer.Should().Be(Provider).And.Be(v2.Issuer);
        v1.Subject.Should().Be("oid-1").And.Be(v2.Subject);
        v1.LegacyIssuer.Should().Be("https://sts.windows.net/tid-1/");
        v2.LegacyIssuer.Should().BeNull();

        // A token of another tenant keeps its own issuer.
        var other = ClaimsNormalizer.Normalize(Token("https://sts.windows.net/tid-2/", "sub-c", "1.0").Select(c => c.Type == "tid" ? new Claim("tid", "tid-2") : c), Options, Provider, TokenKinds.Jwt);
        other.Issuer.Should().Be("https://sts.windows.net/tid-2/");
    }

    [Fact]
    public void Other_providers_keep_sub_even_with_an_oid_claim()
    {
        var principal = ClaimsNormalizer.Normalize(
            [new Claim("sub", "s"), new Claim("oid", "o"), new Claim("preferred_username", "u")], Options, "https://idp", TokenKinds.Jwt);
        principal.Subject.Should().Be("s");
        principal.LegacySubject.Should().BeNull();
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
    public void Dev_provider_is_the_default_and_the_legacy_dev_mode()
    {
        var store = new StoreOptions { PublicUrl = "http://127.0.0.1:5080/" };
        var dev = new AuthOptions().ResolveProviders(store).Should().ContainSingle().Subject;
        dev.Name.Should().Be("dev");
        dev.Issuer.Should().Be("http://127.0.0.1:5080/dev-idp");
        dev.Audience.Should().Be("mcp-store-api");
        dev.Scopes.Should().Contain("mcp-store-api").And.Contain("offline_access");

        new AuthOptions { Mode = AuthMode.Dev, Audience = "" }.ResolveProviders(store).Single().Audience.Should().Be("mcp-store-api");
    }

    [Fact]
    public void Legacy_oidc_mode_replaces_the_dev_provider()
    {
        var store = new StoreOptions { PublicUrl = "http://127.0.0.1:5080" };
        var options = new AuthOptions { Mode = AuthMode.Oidc, Authority = "https://idp/", Audience = " ", ClientId = "web" };
        options.Providers["Dev"] = new AuthProviderOptions { Enabled = true, Type = AuthProviderType.Dev };

        var provider = options.ResolveProviders(store).Should().ContainSingle().Subject;
        provider.Name.Should().Be("oidc");
        provider.Issuer.Should().Be("https://idp");
        provider.Audience.Should().BeNull();
        provider.Accepts("https://idp/").Should().BeTrue();
    }

    [Fact]
    public void Azure_and_duende_providers_get_type_defaults_and_order()
    {
        var store = new StoreOptions { PublicUrl = "http://127.0.0.1:5080" };
        var options = new AuthOptions();
        options.Providers["Duende"] = new AuthProviderOptions { Enabled = true, Type = AuthProviderType.Duende, Order = 2, Authority = "https://localhost:5001/", ClientId = "spa" };
        options.Providers["AzureAd"] = new AuthProviderOptions { Enabled = true, Type = AuthProviderType.AzureAd, Order = 1, TenantId = "tid", ClientId = "app", Audience = "api://mcp-store" };
        options.Providers["Keycloak"] = new AuthProviderOptions { Enabled = false, Authority = "https://kc", ClientId = "x" };

        var providers = options.ResolveProviders(store);

        providers.Select(p => p.Name).Should().Equal("azuread", "duende");
        var azure = providers[0];
        azure.Issuer.Should().Be("https://login.microsoftonline.com/tid/v2.0");
        azure.DisplayName.Should().Be("Microsoft");
        azure.RolesClaim.Should().Be("roles");
        azure.Accepts("https://sts.windows.net/tid/").Should().BeTrue();
        azure.Scheme.Should().Be("Jwt.azuread");
        var duende = providers[1];
        duende.Issuer.Should().Be("https://localhost:5001");
        duende.RolesClaim.Should().Be("role");
        duende.UserInfoFallback.Should().BeTrue();
    }

    [Fact]
    public void Incomplete_providers_fail_fast()
    {
        var store = new StoreOptions { PublicUrl = "http://127.0.0.1:5080" };
        var options = new AuthOptions();
        options.Providers["AzureAd"] = new AuthProviderOptions { Enabled = true, Type = AuthProviderType.AzureAd, ClientId = "app" };
        var act = () => options.ResolveProviders(store);
        act.Should().Throw<InvalidOperationException>().WithMessage("*TenantId*");
    }

    [Fact]
    public void Provider_roles_claim_overrides_the_default()
    {
        var principal = ClaimsNormalizer.Normalize([new Claim("sub", "1"), new Claim("role", "admin"), new Claim("roles", "reader")], Options, "x", TokenKinds.Jwt, "role");
        principal.Roles.Should().Equal("admin");
        principal.IsAdmin.Should().BeTrue();
    }

    [Fact]
    public void Admin_users_are_admins_without_an_admin_role()
    {
        var options = new AuthOptions();
        options.AdminUsers.Add("Owner@Example.com");
        ClaimsNormalizer.Normalize([new Claim("sub", "1"), new Claim("email", "owner@example.com")], options, "x", TokenKinds.Session).IsAdmin.Should().BeTrue();
        ClaimsNormalizer.Normalize([new Claim("sub", "2"), new Claim("email", "someone@example.com")], options, "x", TokenKinds.Session).IsAdmin.Should().BeFalse();
    }
}
