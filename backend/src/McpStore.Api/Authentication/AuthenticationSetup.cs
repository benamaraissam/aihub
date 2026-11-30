using System.Security.Claims;
using McpStore.Api.DevIdp;
using McpStore.Application.Auth;
using McpStore.Application.Interfaces;
using McpStore.Application.Options;
using McpStore.Domain.Entities;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace McpStore.Api.Authentication;

/// <summary>Wires provider-agnostic OAuth 2.0 / OIDC bearer authentication, personal access tokens and authorization policies.</summary>
public static class AuthenticationSetup
{
    public static IServiceCollection AddStoreAuthentication(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var auth = configuration.GetSection(AuthOptions.SectionName).Get<AuthOptions>() ?? new AuthOptions();
        if (auth.Mode == AuthMode.Oidc && string.IsNullOrWhiteSpace(auth.Authority))
        {
            throw new InvalidOperationException("Auth:Authority is required when Auth:Mode is Oidc");
        }

        services.AddHttpClient("oidc", c => c.Timeout = TimeSpan.FromSeconds(10));
        services.AddSingleton<IOidcMetadataProvider, OidcMetadataProvider>();
        services.AddHttpContextAccessor();
        services.AddScoped<Application.Abstractions.ICurrentUser, HttpCurrentUser>();
        if (auth.Mode == AuthMode.Dev)
        {
            services.AddSingleton<DevIdentityProvider>();
        }

        services.AddAuthentication(AuthSchemes.Store)
            .AddPolicyScheme(AuthSchemes.Store, "Bearer (JWT, opaque or personal access token)", o =>
            {
                o.ForwardDefaultSelector = context =>
                {
                    var token = BearerToken.From(context.Request);
                    if (token is null)
                    {
                        return AuthSchemes.Jwt;
                    }

                    if (token.StartsWith(ApiTokenEntity.Prefix, StringComparison.Ordinal))
                    {
                        return AuthSchemes.Pat;
                    }

                    var isJwt = token.Count(c => c == '.') == 2;
                    return !isJwt && auth.Mode == AuthMode.Oidc && auth.UserInfoFallback ? AuthSchemes.Opaque : AuthSchemes.Jwt;
                };
            })
            .AddJwtBearer(AuthSchemes.Jwt, _ => { })
            .AddScheme<AuthenticationSchemeOptions, PatAuthenticationHandler>(AuthSchemes.Pat, _ => { })
            .AddScheme<AuthenticationSchemeOptions, OpaqueTokenAuthenticationHandler>(AuthSchemes.Opaque, _ => { });

        services.AddOptions<JwtBearerOptions>(AuthSchemes.Jwt)
            .Configure<IOptions<AuthOptions>, IOptions<StoreOptions>, IServiceProvider>(ConfigureJwtBearer);

        services.AddAuthorizationBuilder()
            .SetDefaultPolicy(new Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder(AuthSchemes.Store)
                .RequireAuthenticatedUser()
                .RequireClaim(StoreClaims.UserId)
                .Build())
            .AddPolicy(AuthSchemes.AdminPolicy, p => p
                .AddAuthenticationSchemes(AuthSchemes.Store)
                .RequireAuthenticatedUser()
                .RequireClaim(StoreClaims.IsAdmin, "true"));
        return services;
    }

    private static void ConfigureJwtBearer(JwtBearerOptions o, IOptions<AuthOptions> authOptions, IOptions<StoreOptions> storeOptions, IServiceProvider services)
    {
        var auth = authOptions.Value;
        var store = storeOptions.Value;
        var issuer = auth.EffectiveIssuer(store);
        var audience = auth.EffectiveAudience;
        o.MapInboundClaims = false;
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuers = new[] { issuer }.Concat(auth.AcceptedIssuers.Select(i => i.TrimEnd('/'))).Concat(auth.AcceptedIssuers).Distinct().ToList(),
            ValidateIssuer = true,
            ValidateAudience = !string.IsNullOrEmpty(audience),
            ValidAudience = audience,
            ValidateLifetime = true,
            RequireExpirationTime = true,
            ClockSkew = TimeSpan.FromSeconds(auth.ClockSkewSeconds),
            NameClaimType = "preferred_username",
            RoleClaimType = StoreClaims.Role,
        };

        if (auth.Mode == AuthMode.Dev)
        {
            // In-process issuer: validate with its key directly (no discovery round trip).
            var idp = services.GetRequiredService<DevIdentityProvider>();
            o.TokenValidationParameters.IssuerSigningKey = idp.SigningKey;
            o.RequireHttpsMetadata = false;
        }
        else
        {
            o.Authority = issuer;
            o.MetadataAddress = auth.MetadataAddress ?? $"{issuer}/.well-known/openid-configuration";
            o.RequireHttpsMetadata = auth.RequireHttpsMetadata;
            // JWKS are cached and refreshed automatically when an unknown 'kid' shows up.
            o.RefreshOnIssuerKeyNotFound = true;
        }

        o.Events = new JwtBearerEvents
        {
            OnTokenValidated = async context =>
            {
                var principal = ClaimsNormalizer.Normalize(context.Principal!.Claims, auth, issuer, TokenKinds.Jwt);
                var provisioning = context.HttpContext.RequestServices.GetRequiredService<IUserProvisioningService>();
                var aborted = context.HttpContext.RequestAborted;
                try
                {
                    var user = await provisioning.UpsertAsync(principal, aborted);
                    context.Principal = new ClaimsPrincipal(PrincipalFactory.StoreIdentity(user, principal, AuthSchemes.Jwt));
                }
                catch (OperationCanceledException) when (aborted.IsCancellationRequested)
                {
                    // The client went away mid-request: nothing to authenticate, nothing to log as an error.
                    context.NoResult();
                }
            },
            OnChallenge = async context =>
            {
                context.HandleResponse();
                await AuthChallenge.WriteUnauthorizedAsync(context.HttpContext, Describe(context.AuthenticateFailure));
            },
            OnForbidden = context => AuthChallenge.WriteForbiddenAsync(context.HttpContext),
        };
    }

    private static string? Describe(Exception? failure) => failure switch
    {
        null => null,
        SecurityTokenExpiredException => "Token has expired",
        SecurityTokenInvalidAudienceException => "Token audience is not accepted",
        SecurityTokenInvalidIssuerException => "Token issuer is not trusted",
        SecurityTokenSignatureKeyNotFoundException or SecurityTokenInvalidSignatureException => "Token signature is invalid",
        _ => "The access token is invalid",
    };
}
