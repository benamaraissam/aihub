using McpStore.Application.Options;

namespace McpStore.Application.Tests;

public sealed class AuthOptionsTests
{
    private static readonly StoreOptions Store = new() { PublicUrl = "http://127.0.0.1:5080" };

    [Theory]
    [InlineData("AzureAd", null, null, AuthProviderType.AzureAd)]
    [InlineData("Corp", "https://login.microsoftonline.com/tid/v2.0", null, AuthProviderType.AzureAd)]
    [InlineData("Corp", null, "tid", AuthProviderType.AzureAd)]
    [InlineData("Duende", "https://127.0.0.1:5001", null, AuthProviderType.Duende)]
    [InlineData("Sso", "https://kc.example.com/realms/acme", null, AuthProviderType.Keycloak)]
    [InlineData("Okta", "https://acme.okta.com", null, AuthProviderType.Oidc)]
    [InlineData("Dev", null, null, AuthProviderType.Dev)]
    public void FrontendOidc_infers_the_kind_from_the_name_and_authority(string key, string? authority, string? tenant, AuthProviderType expected) =>
        AuthOptions.KindOf(key, new AuthProviderOptions { Authority = authority, TenantId = tenant }).Should().Be(expected);

    [Fact]
    public void An_explicit_type_wins_over_the_name() =>
        AuthOptions.KindOf("AzureAd", new AuthProviderOptions { Type = AuthProviderType.Oidc, Authority = "https://idp" }).Should().Be(AuthProviderType.Oidc);

    [Fact]
    public void Two_registrations_keep_the_spa_and_server_clients_apart()
    {
        var provider = Resolve(new AuthProviderOptions { Enabled = true, TenantId = "tid", SpaClientId = "spa-app", ClientId = "server-app" });
        provider.SpaClientId.Should().Be("spa-app");
        provider.ClientId.Should().Be("server-app");
        provider.ConfiguredName.Should().Be("AzureAd");
        provider.Type.Should().Be(AuthProviderType.AzureAd);
        provider.TenantId.Should().Be("tid");
    }

    [Theory]
    [InlineData("one-app", null)]
    [InlineData(null, "one-app")]
    public void One_registration_serves_both_sides(string? spa, string? server)
    {
        var provider = Resolve(new AuthProviderOptions { Enabled = true, TenantId = "tid", SpaClientId = spa, ClientId = server });
        provider.SpaClientId.Should().Be("one-app");
        provider.ClientId.Should().Be("one-app");
    }

    [Fact]
    public void A_provider_without_any_client_id_is_rejected()
    {
        var act = () => Resolve(new AuthProviderOptions { Enabled = true, TenantId = "tid" });
        act.Should().Throw<InvalidOperationException>().WithMessage("*ClientId or SpaClientId*");
    }

    [Fact]
    public void Only_the_enabled_providers_are_listed_and_dev_is_a_fallback()
    {
        var auth = new AuthOptions();
        auth.Providers["AzureAd"] = new AuthProviderOptions { Enabled = true, TenantId = "tid", ClientId = "app" };
        auth.Providers["Dev"] = new AuthProviderOptions { Enabled = false, Type = AuthProviderType.Dev };
        auth.ResolveProviders(Store).Select(p => p.ConfiguredName).Should().Equal("AzureAd");

        new AuthOptions().ResolveProviders(Store).Should().ContainSingle().Which.IsDev.Should().BeTrue("a fresh install still starts");
    }

    private static AuthProvider Resolve(AuthProviderOptions options)
    {
        var auth = new AuthOptions();
        auth.Providers["AzureAd"] = options;
        return auth.ResolveProviders(Store).Single();
    }
}
