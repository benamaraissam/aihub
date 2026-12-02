using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using McpStore.Api.Tests.Infrastructure;
using McpStore.Application.Abstractions;
using McpStore.Application.Exceptions;
using Microsoft.Extensions.DependencyInjection;

namespace McpStore.Api.Tests;

/// <summary>
/// "Act as each user" connections against a fake OAuth authorization server: the store picks the method, chains the
/// per-user authorization into the store sign-in of MCP clients, stores and refreshes each user's tokens, and exchanges
/// the store sign-in where the authorization server trusts it.
/// </summary>
public sealed class UserConnectionTests(StoreApiFactory factory)
{
    private static string Unique(string prefix) => $"{prefix}-{Guid.NewGuid().ToString("N")[..8]}";

    private static async Task<(string Slug, Guid Id, string GatewayUrl)> CreateRemoteAsync(HttpClient owner, string url)
    {
        using var created = await owner.Post("/api/servers", new JsonObject
        {
            ["name"] = $"io.github.alice/{Unique("user-conn")}",
            ["title"] = "Per-user remote",
            ["summary"] = "A remote server with its own OAuth authorization server, for act-as-each-user tests.",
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
        var json = await created.Json();
        var slug = json.GetProperty("slug").GetString()!;
        var server = await owner.GetJson($"/api/servers/{slug}");
        return (slug, Guid.Parse(server.GetProperty("id").GetString()!), $"{StoreApiFactory.PublicUrl}/gateway/{slug}/mcp");
    }

    private static async Task<Guid> IdOf(HttpClient client) => Guid.Parse((await client.GetJson("/api/auth/me")).GetProperty("id").GetString()!);

    private async Task<IReadOnlyDictionary<string, string>> HeadersAsync(Guid serverId, Guid userId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IConnectionCredentials>().HeadersAsync(serverId, userId, HttpJson.Ct);
    }

    private static async Task<JsonElement> SaveAuthorizationAsync(HttpClient owner, string slug, FakeOAuthServer fake, object? extra = null)
    {
        var body = new JsonObject
        {
            ["mode"] = "oauth_user",
            ["authorization_endpoint"] = fake.Base + "/authorize",
            ["token_endpoint"] = fake.Base + "/token",
            ["registration_endpoint"] = fake.Base + "/register",
            ["scopes"] = "mcp:tools",
            ["proxy_enabled"] = true,
        };
        if (extra is not null)
        {
            foreach (var (key, value) in JsonSerializer.SerializeToNode(extra)!.AsObject())
            {
                body[key] = value?.DeepClone();
            }
        }

        using var saved = await owner.Put($"/api/servers/{slug}/connection", body);
        saved.StatusCode.Should().Be(HttpStatusCode.OK, await saved.Content.ReadAsStringAsync(HttpJson.Ct));
        return await saved.Json();
    }

    [Fact]
    public async Task Discovery_suggests_acting_as_each_user_with_a_one_time_authorization()
    {
        await using var fake = await FakeOAuthServer.StartAsync();
        using var alice = await factory.As("alice");
        var (slug, _, _) = await CreateRemoteAsync(alice, fake.McpUrl);

        var found = await (await alice.Post($"/api/servers/{slug}/connection/discover")).Json();
        found.GetProperty("suggested_mode").GetString().Should().Be("oauth_user");
        found.GetProperty("suggested_user_method").GetString().Should().Be("authorization", "the server has its own authorization server, not the store's");
        found.GetProperty("authorization_endpoint").GetString().Should().Be(fake.Base + "/authorize");
        found.GetProperty("grant_types_supported").EnumerateArray().Select(g => g.GetString()).Should().NotContain("client_credentials");
        found.GetProperty("message").GetString().Should().Contain("authorizes once");
    }

    [Fact]
    public async Task Authorization_needs_a_client_or_a_registration_endpoint()
    {
        await using var fake = await FakeOAuthServer.StartAsync();
        using var alice = await factory.As("alice");
        var (slug, _, _) = await CreateRemoteAsync(alice, fake.McpUrl);

        using var missing = await alice.Put($"/api/servers/{slug}/connection", new
        {
            mode = "oauth_user",
            authorization_endpoint = fake.Base + "/authorize",
            token_endpoint = fake.Base + "/token",
        });
        missing.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await missing.Content.ReadAsStringAsync(HttpJson.Ct)).Should().Contain("/oauth/upstream/callback", "the redirect URI to register is shown");

        var own = await SaveAuthorizationAsync(alice, slug, fake, new { registration_endpoint = (string?)null, client_id = "own-client", client_secret = "own-secret" });
        own.GetProperty("user_method").GetString().Should().Be("authorization");
        own.GetProperty("client_id").GetString().Should().Be("own-client");
        own.GetProperty("client_registered").GetBoolean().Should().BeFalse();
        own.GetProperty("has_client_secret").GetBoolean().Should().BeTrue();
        own.GetProperty("redirect_uri").GetString().Should().Be(StoreApiFactory.PublicUrl + "/oauth/upstream/callback");
    }

    [Fact]
    public async Task Each_user_authorizes_once_during_the_store_sign_in_then_tokens_are_refreshed()
    {
        await using var fake = await FakeOAuthServer.StartAsync();
        using var alice = await factory.As("alice");
        using var bob = await factory.As("bob");
        var (slug, serverId, gatewayUrl) = await CreateRemoteAsync(alice, fake.McpUrl);
        (await alice.Post($"/api/servers/{slug}/shares", new { user_id = await IdOf(bob), role = "viewer" })).StatusCode.Should().Be(HttpStatusCode.OK);

        // No client id: the store registers itself at the server's authorization server.
        var saved = await SaveAuthorizationAsync(alice, slug, fake);
        saved.GetProperty("client_id").GetString().Should().Be(FakeOAuthServer.RegisteredClientId);
        saved.GetProperty("client_registered").GetBoolean().Should().BeTrue();
        (await SaveAuthorizationAsync(alice, slug, fake, new { client_id = FakeOAuthServer.RegisteredClientId }))
            .GetProperty("client_registered").GetBoolean().Should().BeTrue("saving again keeps the registered client");

        // Not connected yet: the gateway says where to connect.
        var bobId = await IdOf(bob);
        (await bob.GetJson($"/api/servers/{slug}/connection")).GetProperty("credential").GetProperty("required").GetBoolean().Should().BeTrue();
        using (var refused = await McpRpc.Post2026Async(bob, $"/gateway/{slug}/mcp", "tools/list", null, 1))
        {
            refused.StatusCode.Should().Be(HttpStatusCode.Conflict);
            (await refused.Content.ReadAsStringAsync(HttpJson.Ct)).Should().Contain($"/servers/{slug}");
        }

        // bob's MCP client signs in to the store for this gateway server: the sign-in continues at the server's
        // authorization server, comes back to the store, then to the client with the store code.
        using var flow = new OAuthFlow(factory);
        var redirect = OAuthFlow.Redirect();
        var clientId = (await flow.RegisterAsync("VS Code", redirect)).GetProperty("client_id").GetString()!;
        var (verifier, challenge) = Pkce.Create();
        var (_, fields) = await flow.ConsentAsync(OAuthFlow.AuthorizeQuery(clientId, redirect, challenge, gatewayUrl));
        using var storeCallback = await flow.CallbackAsync(await flow.SignInUpstreamAsync(await flow.ChooseProviderAsync(fields), "bob"));
        storeCallback.StatusCode.Should().Be(HttpStatusCode.Redirect);
        var upstreamAuthorize = storeCallback.Headers.Location!;
        upstreamAuthorize.GetLeftPart(UriPartial.Path).Should().Be(fake.Base + "/authorize");
        OAuthFlow.Query(upstreamAuthorize, "client_id").Should().Be(FakeOAuthServer.RegisteredClientId);
        OAuthFlow.Query(upstreamAuthorize, "redirect_uri").Should().Be(StoreApiFactory.PublicUrl + "/oauth/upstream/callback");
        OAuthFlow.Query(upstreamAuthorize, "resource").Should().Be(fake.McpUrl);

        fake.NextUser = "bob@upstream";
        fake.ExpiresIn = 30; // below the refresh margin: the gateway refreshes on first use
        using var upstreamBrowser = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false });
        using var approved = await upstreamBrowser.GetAsync(upstreamAuthorize, HttpJson.Ct);
        var back = approved.Headers.Location!;
        back.AbsolutePath.Should().Be("/oauth/upstream/callback");

        // Bound to the browser that signed in: another browser cannot complete it.
        using (var stranger = factory.Anonymous())
        {
            (await stranger.Get(back.PathAndQuery)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }

        using var toClient = await flow.CallbackAsync(back);
        toClient.StatusCode.Should().Be(HttpStatusCode.Redirect, await toClient.Content.ReadAsStringAsync(HttpJson.Ct));
        var clientRedirect = toClient.Headers.Location!;
        clientRedirect.GetLeftPart(UriPartial.Path).Should().Be(redirect);
        using var token = await flow.TokenAsync(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = OAuthFlow.Query(clientRedirect, "code")!,
            ["redirect_uri"] = redirect,
            ["client_id"] = clientId,
            ["code_verifier"] = verifier,
            ["resource"] = gatewayUrl,
        });
        token.StatusCode.Should().Be(HttpStatusCode.OK, await token.Content.ReadAsStringAsync(HttpJson.Ct));

        var credential = (await bob.GetJson($"/api/servers/{slug}/connection")).GetProperty("credential");
        credential.GetProperty("connected").GetBoolean().Should().BeTrue();
        credential.GetProperty("account").GetString().Should().Be("bob@upstream");
        (await bob.GetJson($"/api/servers/{slug}/connection")).ToString().Should().NotContain("refresh", "tokens never leave the store");

        // The gateway sends bob's own token, refreshed shortly before it expires.
        var first = (await HeadersAsync(serverId, bobId))["Authorization"]["Bearer ".Length..];
        fake.UserOf(first).Should().Be("bob@upstream");
        fake.RefreshCount.Should().Be(1);
        fake.ExpiresIn = 3600;
        var second = (await HeadersAsync(serverId, bobId))["Authorization"]["Bearer ".Length..];
        fake.UserOf(second).Should().Be("bob@upstream");

        // alice has not connected: her own requests are refused, bob's token is never used for her.
        var aliceId = await IdOf(alice);
        var aliceMissing = () => HeadersAsync(serverId, aliceId);
        (await aliceMissing.Should().ThrowAsync<AccountNotConnectedException>()).WithMessage("*Connect your account*");

        // Signing in again does not ask again.
        using var again = new OAuthFlow(factory);
        var (_, againFields) = await again.ConsentAsync(OAuthFlow.AuthorizeQuery(clientId, redirect, challenge, gatewayUrl));
        using var direct = await again.CallbackAsync(await again.SignInUpstreamAsync(await again.ChooseProviderAsync(againFields), "bob"));
        direct.Headers.Location!.GetLeftPart(UriPartial.Path).Should().Be(redirect);

        // Disconnect forgets the tokens.
        (await bob.Delete($"/api/servers/{slug}/connection/credential")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await bob.GetJson($"/api/servers/{slug}/connection")).GetProperty("credential").GetProperty("connected").GetBoolean().Should().BeFalse();
        var gone = () => HeadersAsync(serverId, bobId);
        await gone.Should().ThrowAsync<AccountNotConnectedException>();
    }

    [Fact]
    public async Task A_client_signed_in_before_is_challenged_to_sign_in_again_and_the_authorization_is_chained()
    {
        await using var fake = await FakeOAuthServer.StartAsync();
        using var alice = await factory.As("alice");
        var (slug, _, gatewayUrl) = await CreateRemoteAsync(alice, fake.McpUrl);
        (await alice.Put($"/api/servers/{slug}/connection", new { mode = "none", proxy_enabled = true })).StatusCode.Should().Be(HttpStatusCode.OK);

        // alice's MCP client signed in to the gateway server while it was open...
        using var flow = new OAuthFlow(factory);
        var client = await flow.SignInAsync("Early Client", "alice", gatewayUrl);

        // ...then the server starts asking each user to authorize at its own authorization server.
        await SaveAuthorizationAsync(alice, slug, fake);
        using (var challenged = await flow.CallMcpAsync(client.AccessToken, $"/gateway/{slug}/mcp"))
        {
            challenged.StatusCode.Should().Be(HttpStatusCode.Unauthorized, "a challenge makes the client sign in again");
            var header = challenged.Headers.WwwAuthenticate.ToString();
            header.Should().Contain("error=\"invalid_token\"").And.Contain($"/.well-known/oauth-protected-resource/gateway/{slug}/mcp");
        }

        // No silent refresh: the client has to sign in again.
        using (var refresh = await flow.RefreshAsync(client.ClientId, client.RefreshToken))
        {
            refresh.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await refresh.Content.ReadAsStringAsync(HttpJson.Ct)).Should().Contain("invalid_grant").And.Contain("Connect your account");
        }

        // The new sign-in continues at the server's authorization server.
        var (_, fields) = await flow.ConsentAsync(OAuthFlow.AuthorizeQuery(client.ClientId, OAuthFlow.Redirect(), Pkce.Create().Challenge, gatewayUrl));
        using var callback = await flow.CallbackAsync(await flow.SignInUpstreamAsync(await flow.ChooseProviderAsync(fields), "alice"));
        callback.Headers.Location!.GetLeftPart(UriPartial.Path).Should().Be(fake.Base + "/authorize");

        // A personal access token cannot sign in again: it keeps the 409 with the link to the server page.
        using (var pat = await McpRpc.Post2026Async(alice, $"/gateway/{slug}/mcp", "tools/list", null, 1))
        {
            pat.StatusCode.Should().Be(HttpStatusCode.Conflict);
        }
    }

    [Fact]
    public async Task A_token_revoked_at_the_server_is_forgotten_so_the_next_sign_in_asks_again()
    {
        await using var fake = await FakeOAuthServer.StartAsync();
        using var alice = await factory.As("alice");
        var (slug, serverId, _) = await CreateRemoteAsync(alice, fake.McpUrl);
        await SaveAuthorizationAsync(alice, slug, fake);

        using var start = await alice.Post($"/api/servers/{slug}/connection/authorize", new { return_path = $"/servers/{slug}" });
        fake.ExpiresIn = 30;
        using var upstreamBrowser = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false });
        using var approved = await upstreamBrowser.GetAsync(new Uri((await start.Json()).GetProperty("authorization_url").GetString()!), HttpJson.Ct);
        using var anonymous = factory.Anonymous();
        var page = (await anonymous.Get(approved.Headers.Location!.PathAndQuery)).Headers.Location!;
        (await alice.Post("/api/connections/callback", new { code = OAuthFlow.Query(page, "code"), state = OAuthFlow.Query(page, "state") })).StatusCode.Should().Be(HttpStatusCode.OK);

        fake.RejectRefresh = true;
        var aliceId = await IdOf(alice);
        var renew = () => HeadersAsync(serverId, aliceId);
        (await renew.Should().ThrowAsync<AccountNotConnectedException>()).WithMessage("*connect your account again*");
        (await alice.GetJson($"/api/servers/{slug}/connection")).GetProperty("credential").GetProperty("connected").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public async Task Connect_my_account_from_the_store_completes_only_for_the_user_who_started_it()
    {
        await using var fake = await FakeOAuthServer.StartAsync();
        using var alice = await factory.As("alice");
        using var bob = await factory.As("bob");
        var (slug, serverId, _) = await CreateRemoteAsync(alice, fake.McpUrl);
        (await alice.Post($"/api/servers/{slug}/shares", new { user_id = await IdOf(bob), role = "viewer" })).StatusCode.Should().Be(HttpStatusCode.OK);
        await SaveAuthorizationAsync(alice, slug, fake);

        using var start = await alice.Post($"/api/servers/{slug}/connection/authorize", new { return_path = $"/servers/{slug}" });
        start.StatusCode.Should().Be(HttpStatusCode.OK, await start.Content.ReadAsStringAsync(HttpJson.Ct));
        var authorize = new Uri((await start.Json()).GetProperty("authorization_url").GetString()!);
        authorize.GetLeftPart(UriPartial.Path).Should().Be(fake.Base + "/authorize");

        fake.NextUser = "alice@upstream";
        using var upstreamBrowser = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false });
        using var approved = await upstreamBrowser.GetAsync(authorize, HttpJson.Ct);
        using var anonymous = factory.Anonymous();
        using var relayed = await anonymous.Get(approved.Headers.Location!.PathAndQuery);
        relayed.StatusCode.Should().Be(HttpStatusCode.Redirect);
        var page = relayed.Headers.Location!;
        page.GetLeftPart(UriPartial.Path).Should().Be("http://127.0.0.1:4200/connections/callback");
        var body = new { code = OAuthFlow.Query(page, "code"), state = OAuthFlow.Query(page, "state") };

        (await bob.Post("/api/connections/callback", body)).StatusCode.Should().Be(HttpStatusCode.Forbidden, "bob cannot attach alice's authorization to his account");
        using var done = await alice.Post("/api/connections/callback", body);
        done.StatusCode.Should().Be(HttpStatusCode.OK, await done.Content.ReadAsStringAsync(HttpJson.Ct));
        (await done.Json()).GetProperty("return_path").GetString().Should().Be($"/servers/{slug}");

        var aliceId = await IdOf(alice);
        fake.UserOf((await HeadersAsync(serverId, aliceId))["Authorization"]["Bearer ".Length..]).Should().Be("alice@upstream");
        (await alice.GetJson($"/api/servers/{slug}/connection")).GetProperty("credential").GetProperty("account").GetString().Should().Be("alice@upstream");
        (await bob.Post("/api/connections/callback", body)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Token_exchange_trades_the_users_store_sign_in_without_any_step()
    {
        await using var fake = await FakeOAuthServer.StartAsync();
        fake.AdvertiseTokenExchange = true;
        using var alice = await factory.As("alice");
        var (slug, serverId, gatewayUrl) = await CreateRemoteAsync(alice, fake.McpUrl);

        using var noClient = await alice.Put($"/api/servers/{slug}/connection", new { mode = "oauth_user", user_method = "token_exchange", token_endpoint = fake.Base + "/token" });
        noClient.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        using var saved = await alice.Put($"/api/servers/{slug}/connection", new
        {
            mode = "oauth_user",
            user_method = "token_exchange",
            token_endpoint = fake.Base + "/token",
            client_id = FakeOAuthServer.ExchangeClientId,
            client_secret = FakeOAuthServer.ExchangeClientSecret,
            scopes = "mcp:tools",
            proxy_enabled = true,
        });
        saved.StatusCode.Should().Be(HttpStatusCode.OK, await saved.Content.ReadAsStringAsync(HttpJson.Ct));
        var connection = await saved.Json();
        connection.GetProperty("user_method").GetString().Should().Be("token_exchange");
        connection.GetProperty("credential").GetProperty("required").GetBoolean().Should().BeFalse("no step for the user");
        (await saved.Content.ReadAsStringAsync(HttpJson.Ct)).Should().NotContain(FakeOAuthServer.ExchangeClientSecret);

        var aliceId = await IdOf(alice);
        var noSignIn = () => HeadersAsync(serverId, Guid.NewGuid());
        (await noSignIn.Should().ThrowAsync<ConflictException>()).WithMessage("*organization sign-in*");

        // The sign-in of alice's MCP client for this server is not chained (nothing to authorize).
        using var flow = new OAuthFlow(factory);
        await flow.SignInAsync("Exchange Client", "alice", gatewayUrl);
        var token = (await HeadersAsync(serverId, aliceId))["Authorization"]["Bearer ".Length..];
        fake.UserOf(token).Should().Be("exchanged-user");
        fake.LastSubjectToken.Should().NotBeNullOrEmpty();
        fake.ExchangeCount.Should().Be(1);

        // cached until it expires
        (await HeadersAsync(serverId, aliceId))["Authorization"].Should().EndWith(token);
        fake.ExchangeCount.Should().Be(1);
    }
}
