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
/// <c>userinfo</c> endpoint of the providers that allow it. Results are cached for one minute per token hash.
/// </summary>
public sealed class OpaqueTokenAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IOidcMetadataProvider metadata,
    IHttpClientFactory httpClientFactory,
    IMemoryCache cache,
    IOptions<AuthOptions> auth,
    AuthProviderRegistry providers,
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
        if (!cache.TryGetValue(cacheKey, out OpaqueIdentity? found) || found is null)
        {
            // An opaque token does not say who issued it: ask each provider's userinfo endpoint in order.
            foreach (var provider in providers.All.Where(p => p.UserInfoFallback && !p.IsDev))
            {
                var claims = await UserInfoAsync(provider, token);
                if (claims is not null)
                {
                    found = new OpaqueIdentity(provider, claims);
                    cache.Set(cacheKey, found, TimeSpan.FromMinutes(1));
                    break;
                }
            }

            if (found is null)
            {
                return AuthenticateResult.Fail("Token rejected by the userinfo endpoint");
            }
        }

        var principal = ClaimsNormalizer.Normalize(found.Claims, auth.Value, found.Provider.Issuer, TokenKinds.Opaque, found.Provider.RolesClaim);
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

    private async Task<List<Claim>?> UserInfoAsync(AuthProvider provider, string token)
    {
        string? endpoint;
        try
        {
            var document = await metadata.GetAsync(provider, Context.RequestAborted);
            endpoint = document["userinfo_endpoint"]?.GetValue<string>();
        }
        catch (HttpRequestException)
        {
            return null;
        }

        if (string.IsNullOrEmpty(endpoint))
        {
            return null;
        }

        using var client = httpClientFactory.CreateClient("oidc");
        using var request = new HttpRequestMessage(HttpMethod.Get, endpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await client.SendAsync(request, Context.RequestAborted);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(Context.RequestAborted), cancellationToken: Context.RequestAborted);
        var claims = new List<Claim>();
        foreach (var property in json.RootElement.EnumerateObject())
        {
            claims.Add(new Claim(property.Name, property.Value.ValueKind == JsonValueKind.String ? property.Value.GetString()! : property.Value.GetRawText()));
        }

        return claims;
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties) =>
        AuthChallenge.WriteUnauthorizedAsync(Context, "Token rejected by the authorization server");

    protected override Task HandleForbiddenAsync(AuthenticationProperties properties) =>
        AuthChallenge.WriteForbiddenAsync(Context);
}

/// <summary>Userinfo claims of an opaque token and the provider that vouched for it.</summary>
internal sealed record OpaqueIdentity(AuthProvider Provider, List<Claim> Claims);
