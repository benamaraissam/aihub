using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using McpStore.Api.Tests.Infrastructure;

namespace McpStore.Api.Tests;

/// <summary>
/// The store's OAuth 2.1 authorization server for MCP clients, end to end: the development provider plays Entra ID /
/// Duende (the store is its client), the test plays the MCP client and the user's browser.
/// </summary>
public sealed class OAuthServerTests(StoreApiFactory factory)
{
    private const string Store = StoreApiFactory.PublicUrl;

    [Fact]
    public async Task Discovery_points_mcp_clients_at_the_store()
    {
        using var client = factory.Anonymous();
        var prm = await client.GetJson("/.well-known/oauth-protected-resource/gateway/some-server/mcp");
        prm.GetProperty("resource").GetString().Should().Be($"{Store}/gateway/some-server/mcp");
        prm.GetProperty("authorization_servers").EnumerateArray().Select(e => e.GetString()).Should().Equal(Store);
        prm.GetProperty("scopes_supported").EnumerateArray().Select(e => e.GetString()).Should().Contain("mcp");

        var asMeta = await client.GetJson("/.well-known/oauth-authorization-server");
        asMeta.GetProperty("issuer").GetString().Should().Be(Store);
        asMeta.GetProperty("authorization_endpoint").GetString().Should().Be($"{Store}/oauth/authorize");
        asMeta.GetProperty("token_endpoint").GetString().Should().Be($"{Store}/oauth/token");
        asMeta.GetProperty("registration_endpoint").GetString().Should().Be($"{Store}/oauth/register");
        asMeta.GetProperty("code_challenge_methods_supported").EnumerateArray().Select(e => e.GetString()).Should().Equal("S256");
        asMeta.GetProperty("authorization_response_iss_parameter_supported").GetBoolean().Should().BeTrue();
        asMeta.GetProperty("client_id_metadata_document_supported").GetBoolean().Should().BeTrue();
        (await client.GetJson("/.well-known/openid-configuration")).GetProperty("issuer").GetString().Should().Be(Store);
        (await client.GetJson("/oauth/jwks")).GetProperty("keys")[0].GetProperty("kty").GetString().Should().Be("RSA");
    }

    [Fact]
    public async Task A_provider_error_with_accents_comes_back_as_a_valid_redirect()
    {
        using var flow = new OAuthFlow(factory);
        var redirect = OAuthFlow.Redirect();
        var clientId = (await flow.RegisterAsync("Accent Error Client", redirect)).GetProperty("client_id").GetString()!;
        var (_, challenge) = Pkce.Create();
        var (_, fields) = await flow.ConsentAsync(OAuthFlow.AuthorizeQuery(clientId, redirect, challenge));
        var providerUrl = await flow.ChooseProviderAsync(fields);

        // Entra-style refusal: non-ASCII text, a dash and line breaks must not reach the Location header raw.
        var description = Uri.EscapeDataString("Accès refusé – AADSTS7000218: client_secret requis.\r\nTrace ID: 1");
        using var callback = await flow.CallbackAsync(new Uri(
            $"{Store}/oauth/callback?state={Uri.EscapeDataString(OAuthFlow.Query(providerUrl, "state")!)}&error=invalid_client&error_description={description}"));

        callback.StatusCode.Should().Be(HttpStatusCode.Redirect, await callback.Content.ReadAsStringAsync(HttpJson.Ct));
        var back = callback.Headers.Location!;
        back.OriginalString.Should().MatchRegex("^[\\x21-\\x7E]+$", "the Location header stays percent-encoded ASCII");
        OAuthFlow.Query(back, "error").Should().Be("access_denied");
        OAuthFlow.Query(back, "error_description").Should().Contain("Accès refusé – AADSTS7000218");
    }

    [Fact]
    public async Task Mcp_client_signs_in_through_the_store_and_calls_mcp()
    {
        using var flow = new OAuthFlow(factory);
        var redirect = OAuthFlow.Redirect();
        var registered = await flow.RegisterAsync("Flow Test Client", redirect);
        registered.GetProperty("status").GetString().Should().Be("active");
        registered.GetProperty("token_endpoint_auth_method").GetString().Should().Be("none");
        var clientId = registered.GetProperty("client_id").GetString()!;

        var (verifier, challenge) = Pkce.Create();
        var (html, fields) = await flow.ConsentAsync(OAuthFlow.AuthorizeQuery(clientId, redirect, challenge));
        html.Should().Contain("Flow Test Client").And.Contain("127.0.0.1:33418").And.Contain("data-provider=\"dev\"");
        fields.Should().ContainKey("__af");

        var providerUrl = await flow.ChooseProviderAsync(fields);
        providerUrl.GetLeftPart(UriPartial.Path).Should().Be($"{Store}/dev-idp/authorize");
        OAuthFlow.Query(providerUrl, "redirect_uri").Should().Be($"{Store}/oauth/callback");
        OAuthFlow.Query(providerUrl, "scope").Should().Contain("openid").And.Contain("offline_access");
        OAuthFlow.Query(providerUrl, "code_challenge_method").Should().Be("S256");
        OAuthFlow.Query(providerUrl, "client_id").Should().Be("mcp-store-web", "the store uses its single registration at the provider");

        using var callback = await flow.CallbackAsync(await flow.SignInUpstreamAsync(providerUrl, "alice"));
        callback.StatusCode.Should().Be(HttpStatusCode.Redirect, await callback.Content.ReadAsStringAsync(HttpJson.Ct));
        var back = callback.Headers.Location!;
        back.GetLeftPart(UriPartial.Path).Should().Be(redirect);
        OAuthFlow.Query(back, "state").Should().Be("client-state");
        OAuthFlow.Query(back, "iss").Should().Be(Store);

        using var token = await flow.TokenAsync(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = OAuthFlow.Query(back, "code")!,
            ["redirect_uri"] = redirect,
            ["client_id"] = clientId,
            ["code_verifier"] = verifier,
            ["resource"] = OAuthFlow.Mcp,
        });
        token.StatusCode.Should().Be(HttpStatusCode.OK, await token.Content.ReadAsStringAsync(HttpJson.Ct));
        token.Headers.CacheControl!.NoStore.Should().BeTrue();
        var tokens = await token.Json();
        tokens.GetProperty("token_type").GetString().Should().Be("Bearer");
        tokens.GetProperty("scope").GetString().Should().Be("mcp offline_access");
        tokens.GetProperty("expires_in").GetInt32().Should().Be(3600);
        var accessToken = tokens.GetProperty("access_token").GetString()!;

        using var mcp = await flow.CallMcpAsync(accessToken);
        mcp.StatusCode.Should().Be(HttpStatusCode.OK, await mcp.Content.ReadAsStringAsync(HttpJson.Ct));

        // Audience-bound: useless on another resource and on the REST API.
        using var gateway = await flow.CallMcpAsync(accessToken, "/gateway/io-github-modelcontextprotocol-time/mcp");
        gateway.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        gateway.Headers.WwwAuthenticate.ToString().Should().Contain("another resource");
        using var api = factory.Anonymous();
        api.DefaultRequestHeaders.Authorization = new("Bearer", accessToken);
        (await api.Get("/api/auth/me")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Refresh_tokens_rotate_and_a_reused_one_revokes_the_grant()
    {
        using var flow = new OAuthFlow(factory);
        var signedIn = await flow.SignInAsync("Rotation Client", "bob");

        using var first = await flow.RefreshAsync(signedIn.ClientId, signedIn.RefreshToken);
        first.StatusCode.Should().Be(HttpStatusCode.OK, await first.Content.ReadAsStringAsync(HttpJson.Ct));
        var rotated = await first.Json();
        var next = rotated.GetProperty("refresh_token").GetString()!;
        next.Should().NotBe(signedIn.RefreshToken);
        using (var call = await flow.CallMcpAsync(rotated.GetProperty("access_token").GetString()!))
        {
            call.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        // The old token again: theft is assumed, the whole grant goes.
        using var reuse = await flow.RefreshAsync(signedIn.ClientId, signedIn.RefreshToken);
        reuse.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await reuse.Json()).GetProperty("error").GetString().Should().Be("invalid_grant");
        using var afterReuse = await flow.RefreshAsync(signedIn.ClientId, next);
        (await afterReuse.Json()).GetProperty("error").GetString().Should().Be("invalid_grant");
        using var revokedCall = await flow.CallMcpAsync(rotated.GetProperty("access_token").GetString()!);
        revokedCall.StatusCode.Should().Be(HttpStatusCode.Unauthorized, "access tokens die with their grant");
    }

    [Fact]
    public async Task Codes_are_single_use_and_require_pkce_and_the_same_redirect_uri()
    {
        using var flow = new OAuthFlow(factory);
        var redirect = OAuthFlow.Redirect(40001);
        var clientId = (await flow.RegisterAsync("Pkce Client", redirect)).GetProperty("client_id").GetString()!;
        var (verifier, challenge) = Pkce.Create();
        var code = OAuthFlow.Query(await flow.AuthorizeAsync(clientId, redirect, challenge, "bob"), "code")!;
        Dictionary<string, string> Form(string v, string r) => new()
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["redirect_uri"] = r,
            ["client_id"] = clientId,
            ["code_verifier"] = v,
        };

        using var wrongVerifier = await flow.TokenAsync(Form(Pkce.Create().Verifier, redirect));
        var error = await wrongVerifier.Json();
        error.GetProperty("error").GetString().Should().Be("invalid_grant");
        error.GetProperty("error_description").GetString().Should().Contain("PKCE");

        using var burnt = await flow.TokenAsync(Form(verifier, redirect));
        (await burnt.Json()).GetProperty("error_description").GetString().Should().Contain("already been used");

        var second = OAuthFlow.Query(await flow.AuthorizeAsync(clientId, redirect, challenge, "bob"), "code")!;
        code = second;
        using var otherRedirect = await flow.TokenAsync(Form(verifier, OAuthFlow.Redirect(40002)));
        (await otherRedirect.Json()).GetProperty("error_description").GetString().Should().Contain("redirect_uri");
    }

    [Fact]
    public async Task Validated_requests_send_errors_back_to_the_client_with_iss()
    {
        using var flow = new OAuthFlow(factory);
        var redirect = OAuthFlow.Redirect(40010);
        var clientId = (await flow.RegisterAsync("Error Client", redirect)).GetProperty("client_id").GetString()!;

        using var noPkce = await flow.Browser.Get($"/oauth/authorize?response_type=code&client_id={clientId}&redirect_uri={Uri.EscapeDataString(redirect)}&state=s1");
        noPkce.StatusCode.Should().Be(HttpStatusCode.Redirect);
        OAuthFlow.Query(noPkce.Headers.Location!, "error").Should().Be("invalid_request");
        OAuthFlow.Query(noPkce.Headers.Location!, "state").Should().Be("s1");
        OAuthFlow.Query(noPkce.Headers.Location!, "iss").Should().Be(Store);

        using var foreignResource = await flow.Browser.Get($"/oauth/authorize?{OAuthFlow.AuthorizeQuery(clientId, redirect, Pkce.Create().Challenge, "https://evil.example/mcp")}");
        OAuthFlow.Query(foreignResource.Headers.Location!, "error").Should().Be("invalid_target");

        // An unregistered redirect URI is never redirected to: the user sees an error page.
        using var unknownRedirect = await flow.Browser.Get($"/oauth/authorize?{OAuthFlow.AuthorizeQuery(clientId, "http://127.0.0.1:40011/other", Pkce.Create().Challenge)}");
        unknownRedirect.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        unknownRedirect.Content.Headers.ContentType!.MediaType.Should().Be("text/html");
        unknownRedirect.Headers.Contains("Content-Security-Policy").Should().BeTrue();
    }

    [Fact]
    public async Task Loopback_redirect_uris_match_on_any_port()
    {
        using var flow = new OAuthFlow(factory);
        var clientId = (await flow.RegisterAsync("Native App", "http://127.0.0.1/callback")).GetProperty("client_id").GetString()!;
        var (html, _) = await flow.ConsentAsync(OAuthFlow.AuthorizeQuery(clientId, "http://127.0.0.1:51234/callback", Pkce.Create().Challenge));
        html.Should().Contain("Native App");
    }

    [Fact]
    public async Task Registration_rejects_unsafe_clients()
    {
        using var flow = new OAuthFlow(factory);
        using var httpPublic = await flow.PostJsonAsync("/oauth/register", new JsonObject { ["redirect_uris"] = new JsonArray("http://evil.example/cb") });
        httpPublic.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await httpPublic.Json()).GetProperty("error").GetString().Should().Be("invalid_redirect_uri");

        using var javascript = await flow.PostJsonAsync("/oauth/register", new JsonObject { ["redirect_uris"] = new JsonArray("javascript:alert(1)") });
        (await javascript.Json()).GetProperty("error").GetString().Should().Be("invalid_redirect_uri");

        using var confidential = await flow.PostJsonAsync("/oauth/register", new JsonObject
        {
            ["redirect_uris"] = new JsonArray(OAuthFlow.Redirect()),
            ["token_endpoint_auth_method"] = "client_secret_basic",
        });
        (await confidential.Json()).GetProperty("error").GetString().Should().Be("invalid_client_metadata");
    }

    [Fact]
    public async Task Untrusted_https_redirects_wait_for_an_administrator()
    {
        using var flow = new OAuthFlow(factory);
        const string redirect = "https://agent.partner.example/oauth/callback";
        var registered = await flow.RegisterAsync("Partner Agent", redirect);
        registered.GetProperty("status").GetString().Should().Be("pending");
        var clientId = registered.GetProperty("client_id").GetString()!;
        var query = OAuthFlow.AuthorizeQuery(clientId, redirect, Pkce.Create().Challenge);

        using var waiting = await flow.Browser.Get($"/oauth/authorize?{query}");
        waiting.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await waiting.Content.ReadAsStringAsync(HttpJson.Ct)).Should().Contain("waiting for an administrator");

        using var admin = await factory.As("admin");
        var listed = (await admin.GetJson("/api/admin/oauth-clients")).EnumerateArray().Single(c => c.GetProperty("client_id").GetString() == clientId);
        listed.GetProperty("status").GetString().Should().Be("pending");
        listed.GetProperty("kind").GetString().Should().Be("dynamic");
        using var approve = await admin.Put($"/api/admin/oauth-clients/{listed.GetProperty("id").GetString()}/status", new { status = "active" });
        approve.StatusCode.Should().Be(HttpStatusCode.OK);

        var (html, _) = await flow.ConsentAsync(query);
        html.Should().Contain("Partner Agent").And.Contain("agent.partner.example");

        using var bob = await factory.As("bob");
        (await bob.Get("/api/admin/oauth-clients")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Blocking_a_client_stops_its_tokens_at_once_and_unblocking_restores_them()
    {
        using var flow = new OAuthFlow(factory);
        var signedIn = await flow.SignInAsync("Blockable Client", "bob");
        using var admin = await factory.As("admin");
        var id = (await admin.GetJson("/api/admin/oauth-clients")).EnumerateArray()
            .Single(c => c.GetProperty("client_id").GetString() == signedIn.ClientId).GetProperty("id").GetString();

        (await admin.Put($"/api/admin/oauth-clients/{id}/status", new { status = "blocked" })).EnsureSuccessStatusCode();
        using (var blocked = await flow.CallMcpAsync(signedIn.AccessToken))
        {
            blocked.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        using (var refresh = await flow.RefreshAsync(signedIn.ClientId, signedIn.RefreshToken))
        {
            (await refresh.Json()).GetProperty("error").GetString().Should().Be("unauthorized_client");
        }

        (await admin.Put($"/api/admin/oauth-clients/{id}/status", new { status = "active" })).EnsureSuccessStatusCode();
        using (var restored = await flow.CallMcpAsync(signedIn.AccessToken))
        {
            restored.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        var revoked = await (await admin.Post($"/api/admin/oauth-clients/{id}/revoke")).Json();
        revoked.GetProperty("revoked").GetInt32().Should().Be(1);
        using var afterRevoke = await flow.CallMcpAsync(signedIn.AccessToken);
        afterRevoke.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Revocation_endpoint_signs_the_client_out()
    {
        using var flow = new OAuthFlow(factory);
        var signedIn = await flow.SignInAsync("Revoking Client", "bob");
        using var revoke = await flow.Browser.PostAsync(new Uri("/oauth/revoke", UriKind.Relative), new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["token"] = signedIn.RefreshToken,
            ["client_id"] = signedIn.ClientId,
        }), HttpJson.Ct);
        revoke.StatusCode.Should().Be(HttpStatusCode.OK);
        using var call = await flow.CallMcpAsync(signedIn.AccessToken);
        call.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        using var refresh = await flow.RefreshAsync(signedIn.ClientId, signedIn.RefreshToken);
        (await refresh.Json()).GetProperty("error").GetString().Should().Be("invalid_grant");
    }

    [Fact]
    public async Task Consent_and_callback_are_bound_to_the_browser()
    {
        using var victim = new OAuthFlow(factory);
        using var attacker = new OAuthFlow(factory);
        var redirect = OAuthFlow.Redirect(40020);
        var clientId = (await attacker.RegisterAsync("Bound Client", redirect)).GetProperty("client_id").GetString()!;
        var (_, fields) = await attacker.ConsentAsync(OAuthFlow.AuthorizeQuery(clientId, redirect, Pkce.Create().Challenge));

        // The consent form cannot be submitted from another browser (no antiforgery cookie there).
        using (var forged = await victim.Browser.PostAsync(new Uri("/oauth/authorize", UriKind.Relative), new FormUrlEncodedContent(new Dictionary<string, string>(fields) { ["provider"] = "dev" }), HttpJson.Ct))
        {
            forged.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }

        // A sign-in started by one browser cannot be completed by another: the code would go to the wrong person.
        var providerUrl = await attacker.ChooseProviderAsync(fields);
        var callback = await victim.SignInUpstreamAsync(providerUrl, "bob");
        using var hijack = await victim.CallbackAsync(callback);
        hijack.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await hijack.Content.ReadAsStringAsync(HttpJson.Ct)).Should().Contain("not started in this browser");
    }

    [Fact]
    public async Task Metadata_document_clients_are_resolved_from_their_url()
    {
        const string clientId = "https://tools.contoso.example/mcp/client.json";
        var redirect = OAuthFlow.Redirect(40030);
        factory.ClientMetadata.Serve(clientId, new JsonObject
        {
            ["client_id"] = clientId,
            ["client_name"] = "Contoso Agent",
            ["redirect_uris"] = new JsonArray(redirect),
            ["token_endpoint_auth_method"] = "none",
        });
        using var flow = new OAuthFlow(factory);
        var (verifier, challenge) = Pkce.Create();
        var code = OAuthFlow.Query(await flow.AuthorizeAsync(clientId, redirect, challenge, "bob"), "code")!;
        using var token = await flow.TokenAsync(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["redirect_uri"] = redirect,
            ["client_id"] = clientId,
            ["code_verifier"] = verifier,
        });
        token.StatusCode.Should().Be(HttpStatusCode.OK, await token.Content.ReadAsStringAsync(HttpJson.Ct));

        const string impostor = "https://tools.contoso.example/mcp/impostor.json";
        factory.ClientMetadata.Serve(impostor, new JsonObject { ["client_id"] = clientId, ["redirect_uris"] = new JsonArray(redirect) });
        using var mismatch = await flow.Browser.Get($"/oauth/authorize?{OAuthFlow.AuthorizeQuery(impostor, redirect, challenge)}");
        mismatch.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await mismatch.Content.ReadAsStringAsync(HttpJson.Ct)).Should().Contain("Unknown application");

        using var admin = await factory.As("admin");
        (await admin.GetJson("/api/admin/oauth-clients")).EnumerateArray()
            .Single(c => c.GetProperty("client_id").GetString() == clientId).GetProperty("kind").GetString().Should().Be("metadata_document");
    }

    [Fact]
    public async Task Manual_confidential_clients_authenticate_with_their_secret()
    {
        using var admin = await factory.As("admin");
        var redirect = OAuthFlow.Redirect(40040);
        using var created = await admin.Post("/api/admin/oauth-clients", new { name = "Ops Bot", redirect_uris = new[] { redirect }, confidential = true });
        created.StatusCode.Should().Be(HttpStatusCode.Created, await created.Content.ReadAsStringAsync(HttpJson.Ct));
        var body = await created.Json();
        var clientId = body.GetProperty("client").GetProperty("client_id").GetString()!;
        var secret = body.GetProperty("client_secret").GetString()!;
        body.GetProperty("client").GetProperty("confidential").GetBoolean().Should().BeTrue();
        (await admin.GetJson("/api/admin/oauth-clients")).GetRawText().Should().NotContain(secret, "secrets are only shown once");

        using var flow = new OAuthFlow(factory);
        var (verifier, challenge) = Pkce.Create();
        var code = OAuthFlow.Query(await flow.AuthorizeAsync(clientId, redirect, challenge, "bob"), "code")!;
        var form = new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["redirect_uri"] = redirect,
            ["code_verifier"] = verifier,
        };
        using var wrong = await flow.TokenAsync(form, (clientId, "not-the-secret"));
        wrong.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await wrong.Json()).GetProperty("error").GetString().Should().Be("invalid_client");
        wrong.Headers.WwwAuthenticate.ToString().Should().StartWith("Basic");

        using var ok = await flow.TokenAsync(form, (clientId, secret));
        ok.StatusCode.Should().Be(HttpStatusCode.OK, await ok.Content.ReadAsStringAsync(HttpJson.Ct));
    }

    [Fact]
    public async Task Gateway_tokens_are_bound_to_their_server()
    {
        const string resource = $"{Store}/gateway/io-github-modelcontextprotocol-time/mcp";
        using var flow = new OAuthFlow(factory);
        var signedIn = await flow.SignInAsync("Gateway Client", "bob", resource);
        using var onStore = await flow.CallMcpAsync(signedIn.AccessToken);
        onStore.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        using var token = await flow.RefreshAsync(signedIn.ClientId, signedIn.RefreshToken);
        var claims = Claims((await token.Json()).GetProperty("access_token").GetString()!);
        claims.GetProperty("aud").GetString().Should().Be(resource);
        claims.GetProperty("client_id").GetString().Should().Be(signedIn.ClientId);
        claims.GetProperty("iss").GetString().Should().Be(Store);
    }

    private static JsonElement Claims(string jwt)
    {
        var payload = jwt.Split('.')[1].Replace('-', '+').Replace('_', '/');
        payload = payload.PadRight(payload.Length + ((4 - (payload.Length % 4)) % 4), '=');
        return JsonDocument.Parse(Convert.FromBase64String(payload)).RootElement;
    }
}
