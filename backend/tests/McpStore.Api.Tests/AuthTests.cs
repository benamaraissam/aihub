using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using McpStore.Api.DevIdp;
using McpStore.Api.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace McpStore.Api.Tests;

public sealed class AuthTests(StoreApiFactory factory)
{
    private static readonly Uri Me = new("/api/auth/me", UriKind.Relative);

    [Fact]
    public async Task Unauthenticated_request_gets_rfc9728_challenge()
    {
        using var client = factory.Anonymous();
        using var response = await client.GetAsync(Me, TestContext.Current.CancellationToken);
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        response.Headers.WwwAuthenticate.ToString().Should().Contain("resource_metadata=\"http://127.0.0.1:5080/.well-known/oauth-protected-resource\"");

        var prm = await client.GetFromJsonAsync<JsonElement>("/.well-known/oauth-protected-resource", TestContext.Current.CancellationToken);
        prm.GetProperty("authorization_servers")[0].GetString().Should().Be("http://127.0.0.1:5080", "the store is the MCP clients' authorization server");
        prm.GetProperty("resource").GetString().Should().Be("http://127.0.0.1:5080/mcp");
    }

    [Fact]
    public async Task Path_based_resource_metadata_is_served_for_gateway_endpoints()
    {
        using var client = factory.Anonymous();
        var doc = await client.GetFromJsonAsync<JsonElement>("/.well-known/oauth-protected-resource/gateway/demo/mcp", TestContext.Current.CancellationToken);
        doc.GetProperty("resource").GetString().Should().Be("http://127.0.0.1:5080/gateway/demo/mcp");
        var asMeta = await client.GetFromJsonAsync<JsonElement>("/.well-known/oauth-authorization-server", TestContext.Current.CancellationToken);
        asMeta.GetProperty("registration_endpoint").GetString().Should().Be("http://127.0.0.1:5080/oauth/register");
    }

    [Fact]
    public async Task Pkce_login_then_me_returns_admin_with_roles()
    {
        using var client = await factory.As("admin");
        var me = await client.GetFromJsonAsync<JsonElement>(Me, TestContext.Current.CancellationToken);
        me.GetProperty("username").GetString().Should().Be("admin");
        me.GetProperty("is_admin").GetBoolean().Should().BeTrue();
        me.GetProperty("roles").EnumerateArray().Select(r => r.GetString()).Should().Contain("admin");
        me.GetProperty("token_kind").GetString().Should().Be("jwt");
        me.GetProperty("issuer").GetString().Should().Be("http://127.0.0.1:5080/dev-idp");
    }

    [Fact]
    public async Task Pkce_verifier_mismatch_is_rejected()
    {
        using var client = factory.Anonymous();
        var (_, challenge) = Pkce.Create();
        using var authorize = await client.PostAsync(new Uri("/dev-idp/authorize", UriKind.Relative), new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["response_type"] = "code", ["client_id"] = "x", ["redirect_uri"] = "http://localhost:1/cb", ["scope"] = "openid",
            ["code_challenge"] = challenge, ["code_challenge_method"] = "S256", ["username"] = "bob", ["password"] = "bob",
        }), TestContext.Current.CancellationToken);
        authorize.StatusCode.Should().Be(HttpStatusCode.Redirect);
        var code = System.Web.HttpUtility.ParseQueryString(authorize.Headers.Location!.Query)["code"]!;
        using var token = await client.PostAsync(new Uri("/dev-idp/token", UriKind.Relative), new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code", ["code"] = code, ["redirect_uri"] = "http://localhost:1/cb", ["client_id"] = "x", ["code_verifier"] = "wrong",
        }), TestContext.Current.CancellationToken);
        token.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await token.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken)).GetProperty("error").GetString().Should().Be("invalid_grant");
    }

    [Fact]
    public async Task Bad_password_renders_login_again_with_401()
    {
        using var client = factory.Anonymous();
        using var response = await client.PostAsync(new Uri("/dev-idp/authorize", UriKind.Relative), new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["response_type"] = "code", ["client_id"] = "x", ["redirect_uri"] = "http://localhost:1/cb", ["scope"] = "openid",
            ["code_challenge"] = "abc", ["code_challenge_method"] = "S256", ["username"] = "bob", ["password"] = "nope",
        }), TestContext.Current.CancellationToken);
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).Should().Contain("Invalid username or password");
    }

    [Fact]
    public async Task Authorize_rejects_foreign_redirect_uri_and_missing_pkce()
    {
        using var client = factory.Anonymous();
        using var foreign = await client.GetAsync(new Uri("/dev-idp/authorize?response_type=code&client_id=x&redirect_uri=https://evil.example/cb&code_challenge=abc", UriKind.Relative), TestContext.Current.CancellationToken);
        foreign.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        using var noPkce = await client.GetAsync(new Uri("/dev-idp/authorize?response_type=code&client_id=x&redirect_uri=http://127.0.0.1:4200/cb", UriKind.Relative), TestContext.Current.CancellationToken);
        noPkce.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        using var page = await client.GetAsync(new Uri("/dev-idp/authorize?response_type=code&client_id=x&redirect_uri=http://127.0.0.1:4200/cb&code_challenge=abc&state=<script>", UriKind.Relative), TestContext.Current.CancellationToken);
        page.StatusCode.Should().Be(HttpStatusCode.OK);
        (await page.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).Should().NotContain("<script>").And.Contain("&lt;script&gt;");
    }

    [Fact]
    public async Task Refresh_token_rotates_and_issues_new_access_token()
    {
        var tokens = await factory.LoginAsync("bob", "bob");
        var refresh = tokens.GetProperty("refresh_token").GetString()!;
        tokens.GetProperty("id_token").GetString().Should().NotBeNullOrEmpty();
        using var client = factory.Anonymous();
        var form = new Dictionary<string, string> { ["grant_type"] = "refresh_token", ["refresh_token"] = refresh };
        using var first = await client.PostAsync(new Uri("/dev-idp/token", UriKind.Relative), new FormUrlEncodedContent(form), TestContext.Current.CancellationToken);
        first.StatusCode.Should().Be(HttpStatusCode.OK);
        (await first.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken)).GetProperty("access_token").GetString().Should().NotBeNullOrEmpty();
        using var replay = await client.PostAsync(new Uri("/dev-idp/token", UriKind.Relative), new FormUrlEncodedContent(form), TestContext.Current.CancellationToken);
        replay.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Tampered_wrong_audience_expired_and_foreign_key_tokens_are_rejected()
    {
        var idp = factory.Services.GetRequiredService<DevIdentityProvider>();
        var bob = idp.FindUser("bob")!;
        (await Call(idp.CreateAccessToken(bob, "mcp-store-web", "openid"))).Should().Be(HttpStatusCode.OK);
        (await Call(idp.CreateAccessToken(bob, "mcp-store-web", "openid", new Dictionary<string, object> { ["aud"] = "someone-else" }))).Should().Be(HttpStatusCode.Unauthorized);
        (await Call(idp.CreateAccessToken(bob, "mcp-store-web", "openid", lifetime: TimeSpan.FromHours(-1)))).Should().Be(HttpStatusCode.Unauthorized);

        using var other = RSA.Create(2048);
        var forged = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = idp.Issuer,
            Audience = "mcp-store-api",
            Claims = new Dictionary<string, object> { ["sub"] = bob.Subject, ["preferred_username"] = "bob" },
            Expires = DateTime.UtcNow.AddHours(1),
            SigningCredentials = new SigningCredentials(new RsaSecurityKey(other) { KeyId = idp.SigningKey.KeyId }, SecurityAlgorithms.RsaSha256),
        });
        (await Call(forged)).Should().Be(HttpStatusCode.Unauthorized);
        (await Call("not-a-jwt")).Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Personal_access_tokens_authenticate_and_can_be_revoked()
    {
        using var bob = await factory.As("bob");
        using var created = await bob.PostAsJsonAsync("/api/auth/tokens", new { name = "cli", expires_in_days = 30 }, TestContext.Current.CancellationToken);
        created.StatusCode.Should().Be(HttpStatusCode.Created);
        var body = await created.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        var raw = body.GetProperty("token").GetString()!;
        raw.Should().StartWith("mcps_");
        body.GetProperty("prefix").GetString().Should().Be(raw[..12]);

        using var pat = factory.Anonymous();
        pat.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", raw);
        var me = await pat.GetFromJsonAsync<JsonElement>(Me, TestContext.Current.CancellationToken);
        me.GetProperty("token_kind").GetString().Should().Be("pat");
        me.GetProperty("username").GetString().Should().Be("bob");

        var list = await bob.GetFromJsonAsync<JsonElement>("/api/auth/tokens", TestContext.Current.CancellationToken);
        list.EnumerateArray().Should().Contain(t => t.GetProperty("name").GetString() == "cli" && t.GetProperty("last_used_at").ValueKind != JsonValueKind.Null);

        (await Call("mcps_doesnotexist")).Should().Be(HttpStatusCode.Unauthorized);

        using var delete = await bob.DeleteAsync(new Uri($"/api/auth/tokens/{body.GetProperty("id").GetString()}", UriKind.Relative), TestContext.Current.CancellationToken);
        delete.StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await Call(raw)).Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Token_validation_errors_are_422()
    {
        using var bob = await factory.As("bob");
        using var response = await bob.PostAsJsonAsync("/api/auth/tokens", new { name = "", expires_in_days = 0 }, TestContext.Current.CancellationToken);
        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task Dynamic_client_registration_then_authorize_with_registered_redirect()
    {
        using var client = factory.Anonymous();
        using var response = await client.PostAsJsonAsync("/dev-idp/register", new { client_name = "Claude", redirect_uris = new[] { "http://127.0.0.1:9999/cb" } }, TestContext.Current.CancellationToken);
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        var clientId = body.GetProperty("client_id").GetString()!;
        clientId.Should().StartWith("dyn-");
        using var wrong = await client.GetAsync(new Uri($"/dev-idp/authorize?response_type=code&client_id={clientId}&redirect_uri=http://127.0.0.1:1/other&code_challenge=x", UriKind.Relative), TestContext.Current.CancellationToken);
        wrong.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Auth_config_lists_the_providers_in_agentic_schema()
    {
        using var client = factory.Anonymous();
        var config = await client.GetFromJsonAsync<JsonElement>("/api/auth/config", TestContext.Current.CancellationToken);
        var dev = config.GetProperty("providers").EnumerateArray().Single(p => p.GetProperty("kind").GetString() == "dev");
        dev.GetProperty("name").GetString().Should().Be("Dev");
        dev.GetProperty("type").GetString().Should().Be("FrontendOidc");
        dev.GetProperty("clientId").GetString().Should().Be("mcp-store-web");
        dev.GetProperty("authority").GetString().Should().Be("http://127.0.0.1:5080/dev-idp");
        dev.GetProperty("scopes").GetString().Should().Contain("offline_access");
        var jwks = await client.GetFromJsonAsync<JsonElement>("/dev-idp/jwks", TestContext.Current.CancellationToken);
        jwks.GetProperty("keys")[0].GetProperty("kty").GetString().Should().Be("RSA");
    }

    [Fact]
    public async Task Provider_id_token_is_exchanged_for_a_store_session()
    {
        var login = await factory.LoginAsync("admin", "admin");
        using var client = factory.Anonymous();
        using var response = await client.PostAsJsonAsync("/api/auth/dev/token", new { id_token = login.GetProperty("id_token").GetString() }, TestContext.Current.CancellationToken);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var session = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        session.GetProperty("provider").GetString().Should().Be("dev");
        session.GetProperty("user").GetProperty("username").GetString().Should().Be("admin");
        session.GetProperty("expires_at").GetDateTimeOffset().Should().BeAfter(DateTimeOffset.UtcNow.AddHours(1));

        var token = session.GetProperty("token").GetString()!;
        new JsonWebTokenHandler().ReadJsonWebToken(token).Issuer.Should().Be(StoreApiFactory.PublicUrl);
        using var authed = factory.Anonymous();
        authed.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var me = await authed.GetFromJsonAsync<JsonElement>("/api/auth/me", TestContext.Current.CancellationToken);
        me.GetProperty("token_kind").GetString().Should().Be("session");
        me.GetProperty("is_admin").GetBoolean().Should().BeTrue();
        me.GetProperty("roles").EnumerateArray().Select(r => r.GetString()).Should().Contain("admin");

        // A tampered session token is rejected.
        (await Call(token[..^4] + "AAAA")).Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Token_exchange_rejects_bad_requests()
    {
        using var client = factory.Anonymous();
        var ct = TestContext.Current.CancellationToken;
        (await client.PostAsJsonAsync("/api/auth/nope/token", new { id_token = "x" }, ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await client.PostAsJsonAsync("/api/auth/dev/token", new { }, ct)).StatusCode.Should().Be((HttpStatusCode)422);
        (await client.PostAsJsonAsync("/api/auth/dev/token", new { id_token = "not-a-jwt" }, ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var idp = factory.Services.GetRequiredService<DevIdentityProvider>();
        var foreignAudience = idp.CreateAccessToken(idp.FindUser("bob")!, "mcp-store-web", "openid", new Dictionary<string, object> { ["aud"] = "another-app" });
        using var rejected = await client.PostAsJsonAsync("/api/auth/dev/token", new { id_token = foreignAudience }, ct);
        rejected.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await rejected.Content.ReadAsStringAsync(ct)).Should().Contain("another client");
    }

    private async Task<HttpStatusCode> Call(string token)
    {
        using var client = factory.Anonymous();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await client.GetAsync(Me, TestContext.Current.CancellationToken);
        return response.StatusCode;
    }
}
