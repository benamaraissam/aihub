using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using McpStore.Api.Tests.Infrastructure;
using McpStore.Application.Abstractions;
using McpStore.Application.Exceptions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;

namespace McpStore.Api.Tests;

/// <summary>
/// The website sign-in is enough for On-Behalf-Of: the store keeps a renewable sign-in of its backend app when the user
/// signs in to the website, so Test connection works without an MCP client. Uses <c>admin</c>, who never signs in from
/// an MCP client in these tests, so the website sign-in is the only one.
/// </summary>
public sealed class WebsiteSignInTests(StoreApiFactory factory)
{
    private const string AdminSubject = "10000000-0000-0000-0000-000000000001";

    [Fact]
    public async Task Website_sign_in_lets_on_behalf_of_work_without_an_mcp_client()
    {
        using var admin = await WebsiteSessionAsync("admin");
        var userId = Guid.Parse((await admin.GetJson("/api/auth/me")).GetProperty("id").GetString()!);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<IStoreDbContext>();
            var kept = await db.ProviderSignIns.AsNoTracking().SingleAsync(s => s.UserId == userId, HttpJson.Ct);
            kept.Provider.Should().Be("dev");
            kept.RefreshTokenProtected.Should().NotContain("refresh_token", "the refresh token is stored encrypted");
        }

        var serverId = await OnBehalfOfServerAsync(admin);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var credentials = scope.ServiceProvider.GetRequiredService<IConnectionCredentials>();
            var headers = await credentials.HeadersAsync(serverId, userId, HttpJson.Ct);
            var token = new JsonWebToken(headers["Authorization"]["Bearer ".Length..]);
            token.Audiences.Should().Equal("api://mcp-app");
            token.Subject.Should().Be(AdminSubject);
        }

        // Signing out of the website forgets it: nothing left to exchange.
        (await admin.Post("/api/auth/logout")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var other = await OnBehalfOfServerAsync(admin);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var credentials = scope.ServiceProvider.GetRequiredService<IConnectionCredentials>();
            var missing = () => credentials.HeadersAsync(other, userId, HttpJson.Ct);
            (await missing.Should().ThrowAsync<ConflictException>()).WithMessage("*sign out of the store website and sign in again*");
        }
    }

    [Fact]
    public async Task A_website_sign_in_that_cannot_be_renewed_asks_to_sign_in_again()
    {
        using var admin = await WebsiteSessionAsync("admin");
        var userId = Guid.Parse((await admin.GetJson("/api/auth/me")).GetProperty("id").GetString()!);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            // A refresh token the provider no longer accepts (expired, revoked, or issued to another app).
            var db = scope.ServiceProvider.GetRequiredService<IStoreDbContext>();
            var secrets = scope.ServiceProvider.GetRequiredService<ISecretProtector>();
            var kept = await db.ProviderSignIns.SingleAsync(s => s.UserId == userId, HttpJson.Ct);
            kept.RefreshTokenProtected = secrets.Protect(new Dictionary<string, string> { ["refresh_token"] = "no-longer-valid" });
            await db.SaveChangesAsync(HttpJson.Ct);
        }

        var serverId = await OnBehalfOfServerAsync(admin);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var credentials = scope.ServiceProvider.GetRequiredService<IConnectionCredentials>();
            var refused = () => credentials.HeadersAsync(serverId, userId, HttpJson.Ct);
            (await refused.Should().ThrowAsync<AccountNotConnectedException>())
                .WithMessage("Your organization sign-in could not be renewed (*invalid_grant*): sign out of the store website and sign in again.");
            var db = scope.ServiceProvider.GetRequiredService<IStoreDbContext>();
            (await db.ProviderSignIns.AnyAsync(s => s.UserId == userId, HttpJson.Ct)).Should().BeFalse("a sign-in that cannot be renewed is dropped");
        }

        // Test connection shows the same message instead of the provider's raw error.
        var slug = await SlugOf(admin, serverId);
        var test = await (await admin.Post($"/api/servers/{slug}/connection/test")).Json();
        test.GetProperty("ok").GetBoolean().Should().BeFalse();
        test.GetProperty("error").GetString().Should().Contain("sign out of the store website and sign in again");
    }

    /// <summary>Signs in like the SPA: code + PKCE at the provider, then both tokens exchanged for a store session.</summary>
    private async Task<HttpClient> WebsiteSessionAsync(string username)
    {
        var login = await factory.LoginAsync(username, username);
        var client = factory.Anonymous();
        using var exchanged = await client.PostAsJsonAsync("/api/auth/dev/token", new
        {
            id_token = login.GetProperty("id_token").GetString(),
            access_token = login.GetProperty("access_token").GetString(),
        }, HttpJson.Ct);
        exchanged.StatusCode.Should().Be(HttpStatusCode.OK, await exchanged.Content.ReadAsStringAsync(HttpJson.Ct));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", (await exchanged.Json()).GetProperty("token").GetString());
        return client;
    }

    private static async Task<Guid> OnBehalfOfServerAsync(HttpClient owner)
    {
        using var created = await owner.Post("/api/servers", new JsonObject
        {
            ["name"] = $"io.github.admin/obo-{Guid.NewGuid().ToString("N")[..8]}",
            ["title"] = "On-Behalf-Of remote",
            ["summary"] = "A remote server reached with On-Behalf-Of, for website sign-in tests.",
            ["visibility"] = "private",
            ["initial_version"] = new JsonObject
            {
                ["version"] = "1.0.0",
                ["transport"] = "streamable-http",
                ["registry_type"] = "remote",
                ["remote_url"] = "https://mcp.example.com/mcp",
            },
        });
        created.StatusCode.Should().Be(HttpStatusCode.Created, await created.Content.ReadAsStringAsync(HttpJson.Ct));
        var server = await created.Json();
        var slug = server.GetProperty("slug").GetString()!;
        using var saved = await owner.Put($"/api/servers/{slug}/connection", new { mode = "oauth_user", user_method = "on_behalf_of", scopes = "api://mcp-app/.default" });
        saved.StatusCode.Should().Be(HttpStatusCode.OK, await saved.Content.ReadAsStringAsync(HttpJson.Ct));
        return Guid.Parse(server.GetProperty("id").GetString()!);
    }

    private static async Task<string> SlugOf(HttpClient owner, Guid serverId)
    {
        var mine = await owner.GetJson("/api/servers?mine=true&page_size=100");
        return mine.GetProperty("items").EnumerateArray().First(s => s.GetProperty("id").GetString() == serverId.ToString()).GetProperty("slug").GetString()!;
    }
}
