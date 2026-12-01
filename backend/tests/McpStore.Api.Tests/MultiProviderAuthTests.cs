using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using McpStore.Api.DevIdp;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace McpStore.Api.Tests;

/// <summary>Host with two sign-in providers: an external "corp" OIDC provider (primary) and the dev issuer.</summary>
public sealed class MultiProviderFactory : WebApplicationFactory<Program>
{
    public const string CorpIssuer = "https://idp.invalid/tenant";

    private readonly string _dataDirectory = Path.Combine(Path.GetTempPath(), "mcp-store-multi-" + Guid.NewGuid().ToString("N"));

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        Directory.CreateDirectory(_dataDirectory);
        builder.UseEnvironment("Testing");
        builder.UseSetting("Store:PublicUrl", "http://127.0.0.1:5080");
        builder.UseSetting("Store:DataDirectory", _dataDirectory);
        builder.UseSetting("Store:SeedDemoData", "false");
        builder.UseSetting("Database:Provider", "Sqlite");
        builder.UseSetting("ConnectionStrings:Store", $"Data Source={Path.Combine(_dataDirectory, "test.db")}");
        builder.UseSetting("Serilog:MinimumLevel:Default", "Warning");
        builder.UseSetting("AuthProviders:Dev:Enabled", "true");
        builder.UseSetting("AuthProviders:Corp:Enabled", "true");
        builder.UseSetting("AuthProviders:Corp:Type", "AzureAd");
        builder.UseSetting("AuthProviders:Corp:Order", "1");
        builder.UseSetting("AuthProviders:Corp:Authority", CorpIssuer);
        builder.UseSetting("AuthProviders:Corp:SpaClientId", "corp-spa");
        builder.UseSetting("AuthProviders:Corp:ClientId", "corp-server");
        builder.UseSetting("AuthProviders:Corp:Audience", "api://mcp-store");
        builder.UseSetting("AuthProviders:Corp:UserInfoFallback", "false");
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        try
        {
            Directory.Delete(_dataDirectory, recursive: true);
        }
        catch (IOException)
        {
            // best effort
        }
    }
}

public sealed class MultiProviderAuthTests(MultiProviderFactory factory) : IClassFixture<MultiProviderFactory>
{
    private static readonly Uri Me = new("/api/auth/me", UriKind.Relative);

    [Fact]
    public async Task Config_lists_every_enabled_provider_in_order()
    {
        using var client = factory.CreateClient();
        var config = await client.GetFromJsonAsync<JsonElement>("/api/auth/config", TestContext.Current.CancellationToken);
        var providers = config.GetProperty("providers").EnumerateArray().ToList();
        providers.Select(p => p.GetProperty("name").GetString()).Should().Equal("Corp", "Dev");
        providers.Should().OnlyContain(p => p.GetProperty("type").GetString() == "FrontendOidc");
        providers[0].GetProperty("kind").GetString().Should().Be("azuread");
        providers[0].GetProperty("authority").GetString().Should().Be(MultiProviderFactory.CorpIssuer);
        providers[0].GetProperty("clientId").GetString().Should().Be("corp-spa", "the SPA signs in with its own public app");
        providers[0].GetProperty("displayName").GetString().Should().Be("Microsoft");
        providers[1].GetProperty("authority").GetString().Should().Be("http://127.0.0.1:5080/dev-idp");
        config.EnumerateObject().Select(p => p.Name).Should().Equal("providers");
        config.GetRawText().Should().NotContain("corp-server", "the backend's app stays on the server");

        var metadata = await client.GetFromJsonAsync<JsonElement>("/.well-known/oauth-protected-resource/mcp", TestContext.Current.CancellationToken);
        metadata.GetProperty("authorization_servers").EnumerateArray().Select(e => e.GetString())
            .Should().Equal("http://127.0.0.1:5080"); // the store brokers every provider for MCP clients
    }

    [Fact]
    public async Task Tokens_are_validated_by_the_provider_that_issued_them()
    {
        var idp = factory.Services.GetRequiredService<DevIdentityProvider>();
        var admin = idp.FindUser("admin")!;
        var (status, _) = await Call(idp.CreateAccessToken(admin, "mcp-store-web", "openid"));
        status.Should().Be(HttpStatusCode.OK, "dev tokens are routed to the dev scheme even when another provider is primary");

        using var foreign = RSA.Create(2048);
        string Forge(string issuer, string audience) => new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = audience,
            Claims = new Dictionary<string, object> { ["sub"] = "x" },
            Expires = DateTime.UtcNow.AddHours(1),
            SigningCredentials = new SigningCredentials(new RsaSecurityKey(foreign) { KeyId = "k" }, SecurityAlgorithms.RsaSha256),
        });

        // Forged with the dev issuer: the dev scheme checks the signature against the dev key.
        var (devStatus, devError) = await Call(Forge(idp.Issuer, "mcp-store-api"));
        devStatus.Should().Be(HttpStatusCode.Unauthorized);
        devError.Should().Contain("signature");

        // Corp tokens go to the corp scheme, which needs the (unreachable) provider's discovery document.
        var (corpStatus, _) = await Call(Forge(MultiProviderFactory.CorpIssuer, "api://mcp-store"));
        corpStatus.Should().Be(HttpStatusCode.Unauthorized);
    }

    private async Task<(HttpStatusCode Status, string Challenge)> Call(string token)
    {
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await client.GetAsync(Me, TestContext.Current.CancellationToken);
        return (response.StatusCode, response.Headers.WwwAuthenticate.ToString());
    }
}
