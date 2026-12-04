using System.Net;
using System.Text.Json.Nodes;
using McpStore.Api.DevIdp;
using McpStore.Api.Tests.Infrastructure;
using McpStore.Application.Abstractions;
using McpStore.Application.Exceptions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;

namespace McpStore.Api.Tests;

/// <summary>
/// A client app with its own registration and a permission on the store's API calls the gateway with its own provider
/// token: On-Behalf-Of exchanges that token directly, with no stored sign-in (no MCP client grant, no website sign-in).
/// </summary>
public sealed class CallerOnBehalfOfTests(StoreApiFactory factory)
{
    private const string BobSubject = "10000000-0000-0000-0000-000000000003";

    [Fact]
    public async Task The_callers_provider_token_is_exchanged_without_a_stored_sign_in()
    {
        using var bob = await factory.As("bob");
        var (_, serverId) = await OnBehalfOfServerAsync(bob, "https://mcp.example.com/mcp");

        // A user id with no stored sign-in at all: only the caller's token can give the assertion.
        var userId = Guid.NewGuid();
        var token = await factory.TokenFor("bob");
        var headers = await WithCallerAsync(new CallerProviderToken(userId, "dev", token, DateTimeOffset.UtcNow.AddMinutes(5)), () => HeadersAsync(serverId, userId));
        var delegated = new JsonWebToken(headers["Authorization"]["Bearer ".Length..]);
        delegated.Audiences.Should().Equal("api://mcp-app");
        delegated.Subject.Should().Be(BobSubject);
    }

    [Fact]
    public async Task A_token_of_another_application_another_user_or_expired_is_not_exchanged()
    {
        using var bob = await factory.As("bob");
        var idp = factory.Services.GetRequiredService<DevIdentityProvider>();
        var token = await factory.TokenFor("bob");
        var foreign = idp.CreateAccessToken(idp.FindUser("bob")!, "mcp-store-web", "openid", new Dictionary<string, object> { ["aud"] = "another-app" });
        var userId = Guid.NewGuid();
        var soon = DateTimeOffset.UtcNow.AddMinutes(5);

        foreach (var caller in new[]
        {
            new CallerProviderToken(userId, "dev", foreign, soon),                           // not issued for the store's API
            new CallerProviderToken(Guid.NewGuid(), "dev", token, soon),                     // resolved to another user
            new CallerProviderToken(userId, "dev", token, DateTimeOffset.UtcNow.AddMinutes(-1)), // expired
        })
        {
            // A fresh server each time (On-Behalf-Of tokens are cached per server and user).
            var (_, serverId) = await OnBehalfOfServerAsync(bob, "https://mcp.example.com/mcp");
            var missing = () => WithCallerAsync(caller, () => HeadersAsync(serverId, userId));
            (await missing.Should().ThrowAsync<ConflictException>()).WithMessage("*organization sign-in*");
        }
    }

    [Fact]
    public async Task The_gateway_sends_upstream_a_token_exchanged_from_the_callers_own_token()
    {
        await using var fake = await FakeOAuthServer.StartAsync();
        using var bob = await factory.As("bob");
        var (slug, _) = await OnBehalfOfServerAsync(bob, fake.McpUrl);

        using var response = await McpRpc.Post2026Async(bob, $"/gateway/{slug}/mcp", "tools/list", null, 1);
        response.StatusCode.Should().NotBe(HttpStatusCode.Conflict, await response.Content.ReadAsStringAsync(HttpJson.Ct));
        fake.LastMcpToken.Should().NotBeNull("the gateway called the server");
        var upstream = new JsonWebToken(fake.LastMcpToken);
        upstream.Audiences.Should().Equal("api://mcp-app");
        upstream.Subject.Should().Be(BobSubject);
        fake.LastMcpToken.Should().NotBe(await factory.TokenFor("bob"), "the caller's own token never reaches the server");
    }

    private static async Task<T> WithCallerAsync<T>(CallerProviderToken caller, Func<Task<T>> action)
    {
        GatewayCaller.Current = caller;
        try
        {
            return await action();
        }
        finally
        {
            GatewayCaller.Current = null;
        }
    }

    private async Task<IReadOnlyDictionary<string, string>> HeadersAsync(Guid serverId, Guid userId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IConnectionCredentials>().HeadersAsync(serverId, userId, HttpJson.Ct);
    }

    private static async Task<(string Slug, Guid Id)> OnBehalfOfServerAsync(HttpClient owner, string url)
    {
        using var created = await owner.Post("/api/servers", new JsonObject
        {
            ["name"] = $"io.github.bob/caller-obo-{Guid.NewGuid().ToString("N")[..8]}",
            ["title"] = "Caller On-Behalf-Of remote",
            ["summary"] = "A remote server reached with On-Behalf-Of from the caller's own token.",
            ["visibility"] = "private",
            ["initial_version"] = new JsonObject
            {
                ["version"] = "1.0.0",
                ["transport"] = "streamable-http",
                ["registry_type"] = "remote",
                ["remote_url"] = url,
            },
        });
        created.StatusCode.Should().Be(HttpStatusCode.Created, await created.Content.ReadAsStringAsync(HttpJson.Ct));
        var server = await created.Json();
        var slug = server.GetProperty("slug").GetString()!;
        using var saved = await owner.Put($"/api/servers/{slug}/connection", new { mode = "oauth_user", user_method = "on_behalf_of", scopes = "api://mcp-app/.default", proxy_enabled = true });
        saved.StatusCode.Should().Be(HttpStatusCode.OK, await saved.Content.ReadAsStringAsync(HttpJson.Ct));
        return (slug, Guid.Parse(server.GetProperty("id").GetString()!));
    }
}
