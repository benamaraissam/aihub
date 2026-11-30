using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using McpStore.Application.Auth;
using McpStore.Application.Interfaces;
using McpStore.Application.Options;
using McpStore.Application.Services;
using McpStore.Domain.Entities;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace McpStore.Api.Authentication;

/// <summary>
/// Accepts opaque / reference access tokens (e.g. Duende reference tokens) by calling the provider's
/// <c>userinfo</c> endpoint. Results are cached for one minute per token hash.
/// </summary>
public sealed class OpaqueTokenAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IOidcMetadataProvider metadata,
    IHttpClientFactory httpClientFactory,
    IMemoryCache cache,
    IOptions<AuthOptions> auth,
    IOptions<StoreOptions> store,
    IUserProvisioningService provisioning) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var token = BearerToken.From(Request);
        if (token is null)
        {
            return AuthenticateResult.NoResult();
        }

        var cacheKey = "userinfo:" + AccessTokenService.Hash(token);
        if (!cache.TryGetValue(cacheKey, out List<Claim>? claims) || claims is null)
        {
            var document = await metadata.GetAsync(Context.RequestAborted);
            var endpoint = document["userinfo_endpoint"]?.GetValue<string>();
            if (string.IsNullOrEmpty(endpoint))
            {
                return AuthenticateResult.Fail("Opaque token received but the provider has no userinfo endpoint");
            }

            using var client = httpClientFactory.CreateClient("oidc");
            using var request = new HttpRequestMessage(HttpMethod.Get, endpoint);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await client.SendAsync(request, Context.RequestAborted);
            if (!response.IsSuccessStatusCode)
            {
                return AuthenticateResult.Fail("Token rejected by the userinfo endpoint");
            }

            using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(Context.RequestAborted), cancellationToken: Context.RequestAborted);
            claims = [];
            foreach (var property in json.RootElement.EnumerateObject())
            {
                claims.Add(new Claim(property.Name, property.Value.ValueKind == JsonValueKind.String ? property.Value.GetString()! : property.Value.GetRawText()));
            }

            cache.Set(cacheKey, claims, TimeSpan.FromMinutes(1));
        }

        var principal = ClaimsNormalizer.Normalize(claims, auth.Value, auth.Value.EffectiveIssuer(store.Value), TokenKinds.Opaque);
        UserEntity user;
        try
        {
            user = await provisioning.UpsertAsync(principal, Context.RequestAborted);
        }
        catch (OperationCanceledException) when (Context.RequestAborted.IsCancellationRequested)
        {
            // The client went away mid-request: nothing to authenticate, nothing to log as an error.
            return AuthenticateResult.NoResult();
        }

        var identity = PrincipalFactory.StoreIdentity(user, principal, Scheme.Name);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties) =>
        AuthChallenge.WriteUnauthorizedAsync(Context, "Token rejected by the authorization server");

    protected override Task HandleForbiddenAsync(AuthenticationProperties properties) =>
        AuthChallenge.WriteForbiddenAsync(Context);
}
